namespace Volt.Core.Analysis;

/// <param name="Id">As the counters of Windows write it: "0x00000000_0x0000D3F1".</param>
public sealed record GraphicsCard(string Id, string Name, long DedicatedBytes);

/// <summary>The game ran on the card inside the processor although a real one was there.</summary>
public sealed record WrongCard(string Used, string Idle);

/// <summary>
/// Laptops have two graphics cards, and Windows sometimes gives a game the weak one. Everything else then looks normal: that card is
/// busy, and "the graphics card is the limit" would be true and useless.
/// </summary>
public static class GameCard
{
    private const long Real = 2L << 30;

    /// <param name="loads">Average load by the game on each card, percent.</param>
    /// <param name="sharesMemory">Whether a card has no memory of its own; null when unknown. Asked only for the one the game used.</param>
    public static WrongCard? Judge(IReadOnlyDictionary<string, double> loads, IReadOnlyList<GraphicsCard> cards, Func<GraphicsCard, bool?> sharesMemory)
    {
        if (cards.Count < 2 || loads.Count == 0) return null;
        var (id, load) = loads.MaxBy(l => l.Value);
        // A little work on the other card is normal: the finished picture is copied there to be shown.
        if (load < 10 || load < loads.Values.Sum() * 0.9) return null;
        if (cards.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } used) return null;
        var idle = cards.Where(c => c != used && c.DedicatedBytes >= Real).MaxBy(c => c.DedicatedBytes);
        return idle is not null && sharesMemory(used) == true ? new(used.Name, idle.Name) : null;
    }
}
