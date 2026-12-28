using System.Globalization;

namespace Volt.Core.Analysis;

/// <param name="Load">Average share of the graphics card, percent.</param>
/// <param name="MemoryMB">Most video memory of its own at one time.</param>
public sealed record GpuUser(string Name, double Load, double MemoryMB)
{
    /// <summary>Little enough not to matter to a game.</summary>
    public bool Matters => Load >= 10 || MemoryMB >= 1024;
}

/// <summary>Adds up what each program does with the graphics card. Instances are called "pid_123_luid_0x0_0x1_phys_0_eng_2_engtype_3D".</summary>
public sealed class GpuUse
{
    private readonly Dictionary<string, (double Load, double Memory)> _sum = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _game = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private int _samples;

    public void Clear() { lock (_lock) { _sum.Clear(); _game.Clear(); _samples = 0; } }

    /// <summary>What the game itself did on each graphics card, average in percent. Only drawing and computing count, not copying.</summary>
    public IReadOnlyDictionary<string, double> GameByCard { get { lock (_lock) return _game.ToDictionary(g => g.Key, g => g.Value / Math.Max(1, _samples)); } }

    /// <param name="game">Process of the game itself, which is left out.</param>
    /// <param name="nameOf">Name of a process; null = leave it out.</param>
    public void Add(IEnumerable<(string Instance, double Value)> engines, IEnumerable<(string Instance, double Value)> memory, int game, Func<int, string?> nameOf)
    {
        engines = engines.ToList();
        var own = engines.Where(e => e.Value > 0 && Process(e.Instance) == game && Card(e.Instance).Length > 0 && Draws(e.Instance))
            .GroupBy(e => Card(e.Instance), StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, Load: Math.Min(100, g.GroupBy(e => Rest(e.Instance)).Max(x => x.Sum(e => e.Value))))).ToList();
        // A graphics card has several engines that work side by side. Like Task Manager: the busiest one counts.
        var load = engines.Where(e => e.Value > 0).Select(e => (Id: Process(e.Instance), Engine: Rest(e.Instance), e.Value)).Where(e => e.Id > 0 && e.Id != game)
            .Select(e => (Name: nameOf(e.Id), e.Engine, e.Value)).Where(e => e.Name is not null)
            .GroupBy(e => e.Name!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Min(100, g.GroupBy(e => e.Engine).Max(x => x.Sum(e => e.Value))), StringComparer.OrdinalIgnoreCase);
        var held = memory.Where(m => m.Value > 0).Select(m => (Id: Process(m.Instance), m.Value)).Where(m => m.Id > 0 && m.Id != game)
            .Select(m => (Name: nameOf(m.Id), m.Value)).Where(m => m.Name is not null)
            .GroupBy(m => m.Name!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(m => m.Value) / (1 << 20), StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            _samples++;
            foreach (var (card, value) in own) _game[card] = _game.GetValueOrDefault(card) + value;
            foreach (string name in load.Keys.Union(held.Keys, StringComparer.OrdinalIgnoreCase))
            {
                var old = _sum.GetValueOrDefault(name);
                _sum[name] = (old.Load + load.GetValueOrDefault(name), Math.Max(old.Memory, held.GetValueOrDefault(name)));
            }
        }
    }

    public IReadOnlyList<GpuUser> Top(int count = 5)
    {
        lock (_lock)
            return _samples == 0 ? [] : _sum.Select(x => new GpuUser(x.Key, x.Value.Load / _samples, x.Value.Memory)).Where(u => u.Load >= 1 || u.MemoryMB >= 100)
                .OrderByDescending(u => Math.Max(u.Load, u.MemoryMB / 100)).Take(count).ToList();
    }

    /// <summary>
    /// The program that leaves a game too little video memory: it alone holds a quarter of it and at least 2 GB. Null when there
    /// is none or the size of the card is unknown. Windows itself is left out, nobody can close it.
    /// </summary>
    public static GpuUser? Hog(IEnumerable<GpuUser> users, double totalMB) => !(totalMB > 0) ? null
        : users.Where(u => u.MemoryMB >= Math.Max(2048, totalMB / 4) && u.Name.ToLowerInvariant() is not ("dwm" or "system" or "csrss" or "explorer")).MaxBy(u => u.MemoryMB);

    private static int Process(string instance)
    {
        if (!instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) return 0;
        int end = instance.IndexOf('_', 4);
        return end > 4 && int.TryParse(instance.AsSpan(4, end - 4), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0;
    }
    private static string Card(string instance)
    {
        const int length = 21; // "0x00000000_0x0000D3F1"
        int at = instance.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase) + 6;
        return at < 6 || at + length > instance.Length ? "" : instance.Substring(at, length);
    }
    /// <summary>The drivers name their engines "3D", "High Priority 3D", "Compute 0", "Graphics_1"; the others copy and play videos.</summary>
    private static bool Draws(string instance)
    {
        int at = instance.LastIndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && instance.AsSpan(at + 8) is var kind && (kind.EndsWith("3D", StringComparison.OrdinalIgnoreCase) || kind.Contains("Compute", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("Graphics", StringComparison.OrdinalIgnoreCase));
    }
    private static string Rest(string instance) => instance[(instance.IndexOf('_', 4) + 1)..];
}
