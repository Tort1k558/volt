namespace Volt.Core.Analysis;

/// <summary>
/// A program can present through several swap chains at once: the game itself and, for example, an overlay or a video that
/// updates once a second. Every chain has frame times of its own, and in one heap the slow one looks like stutters of a
/// second. Only the chain with the most frames counts.
/// </summary>
public sealed class MainSwapChain
{
    private const double WindowMs = 2000;
    /// <summary>So many frames of another chain while the main one is silent mean that the game has made itself a new one.</summary>
    private const int Takeover = 10;

    private sealed class Chain { public readonly Queue<double> Times = new(); public int SinceMain; }
    private sealed class Program { public readonly Dictionary<ulong, Chain> Chains = []; public ulong Main; }
    private readonly Dictionary<int, Program> _programs = [];

    /// <summary>Whether this frame belongs to the picture that counts.</summary>
    public bool Accept(int process, ulong chain, double timeMs)
    {
        if (!_programs.TryGetValue(process, out var p))
        {
            if (_programs.Count > 200) _programs.Clear();
            _programs[process] = p = new() { Main = chain };
        }
        if (!p.Chains.TryGetValue(chain, out var c)) p.Chains[chain] = c = new();
        c.Times.Enqueue(timeMs);
        if (p.Chains.Count == 1) { while (c.Times.Count > 0 && c.Times.Peek() < timeMs - WindowMs) c.Times.Dequeue(); return true; }

        foreach (var (key, other) in p.Chains.ToList())
        {
            while (other.Times.Count > 0 && other.Times.Peek() < timeMs - WindowMs) other.Times.Dequeue();
            if (other.Times.Count == 0 && key != p.Main) p.Chains.Remove(key);
        }
        if (chain == p.Main) { foreach (var other in p.Chains.Values) other.SinceMain = 0; return true; }
        c.SinceMain++;
        int main = p.Chains.TryGetValue(p.Main, out var m) ? m.Times.Count : 0;
        // Clearly more frames, so that two equally busy chains do not take turns.
        if (c.SinceMain < Takeover || c.SinceMain < Takeover * 3 && c.Times.Count <= main * 1.5) return false;
        if (c.Times.Count <= main * 1.5 && main > 0 && timeMs - m!.Times.Last() < 250) return false;
        p.Main = chain;
        foreach (var other in p.Chains.Values) other.SinceMain = 0;
        return true;
    }
}

/// <summary>
/// When the game was not in front: minimised, or the player was in another window. Many games then draw slowly or not at
/// all, which says nothing about how they run.
/// </summary>
public sealed class AwayTime
{
    private readonly object _lock = new();
    private readonly List<(double T, int Process)> _changes = [];

    /// <param name="process">Owner of the window in front; 0 (between two windows) is ignored.</param>
    public void Seen(double timeMs, int process)
    {
        lock (_lock)
        {
            if (process == 0 || _changes.Count > 0 && _changes[^1].Process == process) return;
            _changes.Add((timeMs, process));
            if (_changes.Count > 4000) _changes.RemoveRange(0, 2000);
        }
    }

    public void Reset() { lock (_lock) _changes.Clear(); }

    /// <summary>
    /// Whether another window was in front at any moment of the span. A game that has never been in front is not judged: its
    /// window may belong to a different process.
    /// </summary>
    public bool During(int game, double fromMs, double toMs)
    {
        lock (_lock)
        {
            int first = _changes.FindIndex(c => c.Process == game);
            if (first < 0) return false;
            for (int i = first; i < _changes.Count; i++)
            {
                double until = i + 1 < _changes.Count ? _changes[i + 1].T : double.PositiveInfinity;
                if (_changes[i].Process != game && _changes[i].T < toMs && until > fromMs) return true;
            }
            return false;
        }
    }
}
