namespace Volt.Core.Analysis;

/// <summary>
/// Decides whose frames count when no game has been detected. The program with the most frames is the wrong answer: a video
/// on the second monitor beats a game in its menu. What the user has in front and what keeps drawing is the right one, and
/// the choice stays, also while the user looks at something else for a moment.
/// </summary>
/// <param name="ordinary">Browsers, players and the like: they draw all the time, but nobody records them on purpose.</param>
public sealed class FrameTarget(Func<int, bool> ordinary, Func<int, bool> alive)
{
    /// <summary>Drawing at least so often per second; a clock or a blinking cursor does less.</summary>
    public const double LeastPerSecond = 15;
    /// <summary>Looks in a row, about seconds, before the choice changes.</summary>
    public const int Patience = 3;

    private int? _candidate;
    private int _seen, _silent;
    private bool _guessed;

    public int? Current { get; private set; }
    /// <summary>The choice may still change: nothing chosen, only guessed, or an ordinary program.</summary>
    public bool Open => Current is not { } c || _guessed || ordinary(c);

    public void Reset() => (Current, _candidate, _seen, _silent, _guessed) = (null, null, 0, 0, false);

    /// <param name="frames">Frames per process since the last look, without Volt and the parts of Windows.</param>
    /// <param name="front">Owner of the window in front; null when unknown.</param>
    /// <param name="recording">A recording keeps its game: another one would mix two games in one chart.</param>
    public int? Look(IReadOnlyDictionary<int, int> frames, int? front, double seconds, bool recording)
    {
        bool Draws(int pid) => frames.GetValueOrDefault(pid) >= LeastPerSecond * seconds;
        if (!recording && Current is { } gone && !alive(gone)) Reset();

        int? candidate = front is { } f && Draws(f) ? f : null;
        _seen = candidate is not null && candidate == _candidate ? _seen + 1 : 1;
        _candidate = candidate;
        _silent = Current is { } c && !Draws(c) ? _silent + 1 : 0;

        if (candidate is { } next)
        {
            if (Current is null) Choose(next, guessed: false);
            else if (next == Current) _guessed = false;
            else if (_seen >= Patience && (Open ? !ordinary(next) || _guessed : !recording && !ordinary(next))) Choose(next, guessed: false);
        }
        // Nothing in front draws; some games draw from another process than the one that owns the window.
        if (Current is null || _guessed && _silent >= Patience)
        {
            int? busiest = frames.Where(x => Draws(x.Key) && !ordinary(x.Key)).OrderByDescending(x => x.Value).Select(x => (int?)x.Key).FirstOrDefault();
            if (busiest is { } b && b != Current) Choose(b, guessed: true);
        }
        return Current;
    }

    private void Choose(int pid, bool guessed) => (Current, _guessed, _silent) = (pid, guessed, 0);
}
