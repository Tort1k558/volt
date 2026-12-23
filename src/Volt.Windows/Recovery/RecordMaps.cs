namespace Volt.Windows.Recovery;

/// <summary>
/// A value for every record number of a file table. It is stored in pages that are created when they are needed and never
/// copied: a dictionary with millions of entries doubles its memory every time it grows and leaves the old half as waste.
/// </summary>
internal sealed class PagedMap<T> where T : struct, IEquatable<T>
{
    private const int Bits = 14, PageSize = 1 << Bits;
    private T[]?[] _pages = [];

    /// <summary>The default value of the type when nothing was stored.</summary>
    public T this[long number]
    {
        get => number >= 0 && number >> Bits < _pages.Length && _pages[number >> Bits] is { } page ? page[number & (PageSize - 1)] : default;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(number);
            int at = checked((int)(number >> Bits));
            if (at >= _pages.Length) Array.Resize(ref _pages, Math.Max(at + 1, _pages.Length * 3 / 2));
            (_pages[at] ??= new T[PageSize])[number & (PageSize - 1)] = value;
        }
    }
}

internal readonly record struct LostFolderRecord(string Name, long Parent, ushort Sequence, bool Used);

/// <summary>The folders of a file table by record number. Names repeat a lot ("src", "bin"), so each is kept once.</summary>
internal sealed class FolderMap
{
    private const int Bits = 12, PageSize = 1 << Bits;
    private readonly PagedMap<int> _index = new(); // place in the list, counted from 1
    private readonly List<LostFolderRecord[]> _pages = [];
    private readonly HashSet<string> _names = [];
    public int Count { get; private set; }

    public bool TryGetValue(long number, out LostFolderRecord folder)
    {
        int at = _index[number] - 1;
        folder = at < 0 ? default : _pages[at >> Bits][at & (PageSize - 1)];
        return at >= 0;
    }

    public void Set(long number, LostFolderRecord folder)
    {
        if (_names.TryGetValue(folder.Name, out string? known)) folder = folder with { Name = known };
        else _names.Add(folder.Name);
        int at = _index[number] - 1;
        if (at < 0)
        {
            at = Count++;
            if (at >> Bits == _pages.Count) _pages.Add(new LostFolderRecord[PageSize]);
            _index[number] = Count;
        }
        _pages[at >> Bits][at & (PageSize - 1)] = folder;
    }

    public void TryAdd(long number, LostFolderRecord folder) { if (_index[number] == 0) Set(number, folder); }
}
