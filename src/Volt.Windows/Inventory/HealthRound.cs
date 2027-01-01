namespace Volt.Windows.Inventory;

/// <summary>
/// The answers of one run of the checks. A check that took too long is in it as "late"; when its answer comes after all, it takes that
/// place, and nobody has to ask the others once more.
/// </summary>
public sealed class HealthRound
{
    private readonly Lock _gate = new();
    private readonly List<List<HealthItem>> _parts;

    internal HealthRound(int checks) => _parts = [.. Enumerable.Range(0, checks).Select(_ => new List<HealthItem>())];

    /// <summary>A late answer has come. Raised on the thread of that check.</summary>
    public event Action? Changed;

    /// <summary>In the order of the checks.</summary>
    public List<HealthItem> Items { get { lock (_gate) return _parts.SelectMany(p => p).ToList(); } }

    internal void Set(int check, List<HealthItem> answer) { lock (_gate) _parts[check] = answer; }

    internal void Arrive(int check, List<HealthItem> answer)
    {
        Set(check, answer);
        Changed?.Invoke();
    }

    /// <summary>Puts the answers of another run behind these, and its late ones when they come.</summary>
    internal HealthRound With(HealthRound other)
    {
        int place;
        lock (_gate) { place = _parts.Count; _parts.Add([]); }
        other.Changed += () => Arrive(place, other.Items);
        Set(place, other.Items); // after listening, so that nothing is missed in between
        return this;
    }
}
