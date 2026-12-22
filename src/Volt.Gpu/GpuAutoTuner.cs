namespace Volt.Gpu;

public enum TuneOutcome { Ok, Errors, DriverReset, TooHot, Cancelled }

/// <summary>Result of one load. Score is work per second; missing sensor values are NaN.</summary>
public sealed record TuneRun(TuneOutcome Outcome, double Score, double PowerW, double Temperature, double Hotspot, double FanRpm, double ClockMhz);

/// <summary>The card as the tuner sees it: real (ADLX and Direct3D) or simulated in tests.</summary>
public interface ITunableGpu
{
    TuningRange VoltageRange { get; }
    int Voltage { get; }
    TuningRange? PowerRange { get; }
    int PowerLimit { get; }
    void SetVoltage(int millivolts);
    void SetPowerLimit(int percent);
    void ResetToFactory();
    /// <summary>Full steady load: <paramref name="warmUp"/> first, then values are averaged over <paramref name="measure"/>.</summary>
    TuneRun Steady(TimeSpan warmUp, TimeSpan measure, CancellationToken token);
    /// <summary>Short bursts with pauses. The card then reaches its highest clocks, where too low a voltage shows first.</summary>
    TuneRun Bursts(TimeSpan duration, CancellationToken token);
    /// <summary>Time for the driver to come back after a reset.</summary>
    void Settle(CancellationToken token);
}

public enum TunePhase { Baseline, Search, Power, Verify, Result }
/// <param name="Percent">0..100 of the expected time.</param>
public sealed record TuneProgress(TunePhase Phase, int Voltage, int PowerLimit, double Percent);

public enum TuneEnd
{
    Done,
    /// <summary>Errors or a reset at factory settings: the card is unstable by itself.</summary>
    UnstableAtFactory,
    TooHot,
    /// <summary>The card tolerates no useful undervolt.</summary>
    NoReserve,
    Cancelled,
    Failed,
}

/// <param name="Limit">Lowest voltage that passed the quick checks.</param>
/// <param name="ReachedLimit">False when the search ended at its depth limit rather than at a failure.</param>
public sealed record TuneResult(TuneEnd End, int FactoryVoltage, int Voltage, int Limit, bool ReachedLimit, int PowerLimit, TuneRun? Before, TuneRun? After, string Detail = "");

public sealed record TuneOptions
{
    /// <summary>True: keep the speed and turn the reserve into lower power. False: leave the power limit and take the speed.</summary>
    public bool Quiet { get; init; } = true;
    public int StepMv { get; init; } = 15;
    /// <summary>Steps back from the lowest voltage that passed. Games are more varied than any test.</summary>
    public int MarginSteps { get; init; } = 2;
    public int MaxDepthMv { get; init; } = 180;
    public TimeSpan WarmUp { get; init; } = TimeSpan.FromSeconds(90);
    public TimeSpan Measure { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan StepSteady { get; init; } = TimeSpan.FromSeconds(12);
    public TimeSpan StepBursts { get; init; } = TimeSpan.FromSeconds(25);
    public TimeSpan Verify { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// Finds the lowest stable voltage of a graphics card. It goes down in small steps and checks every step under a steady
/// and a bursty load; the first failure ends the search, so the card is pushed over its limit once, not repeatedly.
/// Then it steps back by a margin and verifies for longer. Whatever goes wrong, the card ends at factory settings.
/// </summary>
public sealed class GpuAutoTuner(ITunableGpu gpu, TuneOptions options, Action<TuneProgress>? report = null)
{
    /// <summary>The quiet mode accepts this share of the original speed: the noise of the measurement.</summary>
    public const double KeepSpeed = 0.99;
    private double _done, _expected = 1;

    public TuneResult Run(CancellationToken token)
    {
        int factory = 0;
        TuneRun? before = null;
        bool keep = false;
        TuneResult End(TuneEnd end, string detail = "") => new(end, factory, factory, factory, false, 0, before, null, detail);
        try
        {
            gpu.ResetToFactory();
            factory = gpu.Voltage;
            int step = Math.Max(1, options.StepMv), floor = Math.Max(gpu.VoltageRange.Min, factory - options.MaxDepthMv);
            double soak = (options.WarmUp + options.Measure).TotalSeconds, check = (options.StepSteady + options.StepBursts).TotalSeconds;
            _expected = soak * 2 + check * ((factory - floor) / step * 0.7 + (options.Quiet ? 2 : 0)) + options.Verify.TotalSeconds;

            Report(TunePhase.Baseline, 0);
            before = gpu.Steady(options.WarmUp, options.Measure, token);
            if (before.Outcome == TuneOutcome.Ok)
            {
                var bursts = gpu.Bursts(options.StepBursts, token);
                if (bursts.Outcome != TuneOutcome.Ok) before = before with { Outcome = bursts.Outcome };
            }
            if (Stop(before.Outcome) is { } early) return End(early);
            Report(TunePhase.Search, soak);

            // Down until the first failure or the depth limit.
            int limit = factory;
            bool failed = false;
            for (int v = factory - step; v >= floor; v -= step)
            {
                Apply(v, 0);
                Report(TunePhase.Search, 0);
                var outcome = Check(token);
                _done += check;
                if (outcome is TuneOutcome.Cancelled or TuneOutcome.TooHot) return End(outcome == TuneOutcome.Cancelled ? TuneEnd.Cancelled : TuneEnd.TooHot);
                if (outcome != TuneOutcome.Ok) { failed = true; Recover(token); break; }
                limit = v;
            }

            // The margin is kept even without a failure: the depth limit is not a proof of stability in every game.
            for (int voltage = limit + step * options.MarginSteps; voltage < factory; voltage += step)
            {
                int power = 0;
                Apply(voltage, 0);
                if (options.Quiet && gpu.PowerRange is { } range)
                {
                    _done = Math.Max(_done, _expected - soak - options.Verify.TotalSeconds - check * 2);
                    foreach (int candidate in new[] { range.Min / 2, range.Min }.Where(p => p < 0).Distinct())
                    {
                        Apply(voltage, candidate);
                        Report(TunePhase.Power, 0);
                        var trial = gpu.Steady(options.StepSteady, options.Measure, token);
                        if (Stop(trial.Outcome) is TuneEnd.Cancelled or TuneEnd.TooHot) return End(Stop(trial.Outcome)!.Value);
                        // Comparable: both runs are averages of a warm card under the same load.
                        if (trial.Outcome != TuneOutcome.Ok || trial.Score < before.Score * KeepSpeed) break;
                        power = candidate;
                    }
                    Apply(voltage, power);
                }

                _done = Math.Max(_done, _expected - soak - options.Verify.TotalSeconds);
                Report(TunePhase.Verify, 0);
                var verify = Verify(voltage, power, token);
                if (verify is TuneOutcome.Cancelled or TuneOutcome.TooHot) return End(Stop(verify)!.Value);
                if (verify != TuneOutcome.Ok) { failed = true; Recover(token); continue; }

                _done = _expected - soak;
                Report(TunePhase.Result, 0);
                var after = gpu.Steady(options.WarmUp, options.Measure, token);
                if (Stop(after.Outcome) is TuneEnd.Cancelled or TuneEnd.TooHot) return End(Stop(after.Outcome)!.Value);
                if (after.Outcome != TuneOutcome.Ok) { failed = true; Recover(token); continue; }
                if (gpu.Voltage != voltage) return End(TuneEnd.Failed, $"voltage reads {gpu.Voltage} instead of {voltage} mV");
                keep = true;
                return new(TuneEnd.Done, factory, voltage, limit, failed, power, before, after);
            }
            return End(TuneEnd.NoReserve);
        }
        catch (OperationCanceledException) { return End(TuneEnd.Cancelled); }
        catch (Exception ex) { return End(TuneEnd.Failed, ex.Message); }
        finally
        {
            if (!keep) ResetSafely();
        }
    }

    private static TuneEnd? Stop(TuneOutcome outcome) => outcome switch
    {
        TuneOutcome.Ok => null, TuneOutcome.Cancelled => TuneEnd.Cancelled, TuneOutcome.TooHot => TuneEnd.TooHot, _ => TuneEnd.UnstableAtFactory,
    };

    private TuneOutcome Check(CancellationToken token)
    {
        var steady = gpu.Steady(TimeSpan.Zero, options.StepSteady, token).Outcome;
        return steady != TuneOutcome.Ok ? steady : gpu.Bursts(options.StepBursts, token).Outcome;
    }

    /// <summary>Alternates both loads: temperature and clock keep changing, like in a game.</summary>
    private TuneOutcome Verify(int voltage, int power, CancellationToken token)
    {
        const int rounds = 5;
        for (int i = 0; i < rounds; i++)
        {
            var steady = gpu.Steady(TimeSpan.Zero, options.Verify / rounds * 0.4, token).Outcome;
            if (steady != TuneOutcome.Ok) return steady;
            var bursts = gpu.Bursts(options.Verify / rounds * 0.6, token).Outcome;
            if (bursts != TuneOutcome.Ok) return bursts;
            _done += options.Verify.TotalSeconds / rounds;
            report?.Invoke(new(TunePhase.Verify, voltage, power, Percent));
        }
        return TuneOutcome.Ok;
    }

    private void Apply(int voltage, int power)
    {
        gpu.SetVoltage(voltage);
        if (gpu.PowerRange is not null && gpu.PowerLimit != power) gpu.SetPowerLimit(power);
        // A driver that silently ignores the value would make every later conclusion wrong.
        if (Math.Abs(gpu.Voltage - voltage) > 1) throw new InvalidOperationException($"voltage reads {gpu.Voltage} instead of {voltage} mV");
    }

    private void Recover(CancellationToken token)
    {
        gpu.Settle(token);
        ResetSafely();
    }

    private void ResetSafely()
    {
        for (int i = 0; ; i++)
        {
            try { gpu.ResetToFactory(); return; }
            catch (Exception) when (i < 5) { Thread.Sleep(options.Verify > TimeSpan.FromSeconds(10) ? 2000 : 1); }
        }
    }

    private double Percent => Math.Clamp(_done / _expected * 100, 0, 99);

    private void Report(TunePhase phase, double add)
    {
        _done += add;
        report?.Invoke(new(phase, gpu.Voltage, gpu.PowerLimit, Percent));
    }
}

/// <summary>
/// A card that exists only in memory: used by tests and to look at the page without touching real hardware. Lower
/// voltage lowers power; under a power limit the reserve becomes speed, like on real cards.
/// </summary>
public sealed class SimulatedGpu : ITunableGpu
{
    public int FactoryVoltage { get; init; } = 1200;
    /// <summary>Below these voltages the steady and the bursty load fail.</summary>
    public int SteadyLimit { get; init; } = 1040;
    public int BurstLimit { get; init; } = 1090;
    /// <summary>Fails only in long bursts (seconds), which quick checks miss.</summary>
    public int LongRunLimit { get; init; }
    public TuneOutcome Failure { get; init; } = TuneOutcome.DriverReset;
    public TimeSpan Delay { get; init; }
    public int Failures { get; private set; }
    public int LowestSeen { get; private set; } = int.MaxValue;
    public List<string> Log { get; } = [];

    public TuningRange VoltageRange { get; init; } = new(887, 1200, 1);
    public TuningRange? PowerRange { get; init; } = new(-6, 15, 1);
    public int Voltage { get; private set; } = 1200;
    public int PowerLimit { get; private set; }
    public bool AtFactory => Voltage == FactoryVoltage && PowerLimit == 0;

    public void SetVoltage(int millivolts) { Voltage = millivolts; LowestSeen = Math.Min(LowestSeen, millivolts); Log.Add($"v{millivolts}"); }
    public void SetPowerLimit(int percent) { PowerLimit = percent; Log.Add($"p{percent}"); }
    public void ResetToFactory() { Voltage = FactoryVoltage; PowerLimit = 0; Log.Add("reset"); }
    public void Settle(CancellationToken token) { }

    public TuneRun Steady(TimeSpan warmUp, TimeSpan measure, CancellationToken token) => Load(Voltage < SteadyLimit, token);
    public TuneRun Bursts(TimeSpan duration, CancellationToken token) =>
        Load(Voltage < BurstLimit || Voltage < LongRunLimit && duration > TimeSpan.FromSeconds(30), token);

    private TuneRun Load(bool fails, CancellationToken token)
    {
        if (Delay > TimeSpan.Zero) token.WaitHandle.WaitOne(Delay);
        if (token.IsCancellationRequested) return new(TuneOutcome.Cancelled, 0, 0, 0, 0, 0, 0);
        if (fails) { Failures++; return new(Failure, 0, 0, 0, 0, 0, 0); }
        double watts = 186 * (1 + PowerLimit / 100.0), relative = Voltage / (double)FactoryVoltage;
        double clock = 2350 * Math.Pow(watts / 186 / (relative * relative), 0.45);
        return new(TuneOutcome.Ok, clock / 2350 * 100, watts, 62 + (watts - 186) * 0.3, 80 + (watts - 186) * 0.4, 1500 + (watts - 186) * 18, clock);
    }
}
