using System.Collections.ObjectModel;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <summary>One tab of a section: an existing page shown inside the section.</summary>
public sealed class HubSection(string key, PageViewModel page) : ObservableObject
{
    /// <summary>The page's former navigation key ("nav.sessions"): keeps --page=, search and tests working.</summary>
    public string Key { get; } = key;
    public PageViewModel Page { get; } = page;
    public string Title => Loc.T(Key);
    public void Refresh() => Raise(nameof(Title));
}

/// <summary>
/// A navigation section that groups related pages as tabs (for example Recordings = Sessions · Compare · Games),
/// so the side bar stays short. Child pages hide their own big title (<see cref="PageViewModel.IsHosted"/>).
/// </summary>
public sealed class HubViewModel : PageViewModel
{
    private HubSection _selected;

    public HubViewModel(MainViewModel main, string titleKey, params HubSection[] sections) : base(main)
    {
        TitleKey = titleKey;
        foreach (var s in sections)
        {
            s.Page.IsHosted = true;
            Sections.Add(s);
        }
        _selected = Sections[0];
    }

    public string TitleKey { get; }
    public string Title => Loc.T(TitleKey);
    public ObservableCollection<HubSection> Sections { get; } = [];

    public HubSection Selected
    {
        get => _selected;
        set
        {
            if (value is null || !Set(ref _selected, value)) return;
            Raise(nameof(CurrentPage));
            value.Page.OnShown();
        }
    }

    public PageViewModel CurrentPage => _selected.Page;

    public bool Contains(PageViewModel page) => Sections.Any(s => s.Page == page);

    public void Show(PageViewModel page)
    {
        if (Sections.FirstOrDefault(s => s.Page == page) is { } s) Selected = s;
    }

    public override void OnShown() => _selected.Page.OnShown();
    public override void OnTick() => _selected.Page.OnTick();

    public override void OnLanguageChanged()
    {
        foreach (var s in Sections) { s.Refresh(); s.Page.OnLanguageChanged(); }
        Raise(nameof(Title));
    }
}
