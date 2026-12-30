using System.Collections.ObjectModel;
using System.Windows.Input;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Desktop.ViewModels;

/// <summary>One thing the overlay can show, as a chip that is on or off.</summary>
public sealed class OverlayItemRow(string key, string title, OverlayViewModel owner) : ObservableObject
{
    public string Key => key;
    public string Title => title;
    public bool On { get => owner.Has(key); set { owner.Toggle(key, value); Raise(); } }
    public void Refresh() => Raise(nameof(On));
}

public sealed record OverlayGroupRow(string Key, IReadOnlyList<OverlayItemRow> Items) : SpokenRecord
{
    public string Title => Loc.T("overlay.group." + Key);
    public bool IsSensors => Key == "sensors";
}

public sealed record OverlaySensor(string Key, string Title)
{
    public override string ToString() => Title;
}

/// <summary>What the overlay shows, in which order and how it looks. Every change is visible at once in the preview and in the game.</summary>
public sealed class OverlayViewModel : PageViewModel
{
    private string _filter = "";
    private RelayCommand? _toggle, _preset, _up, _down, _add, _remove;

    public OverlayViewModel(MainViewModel main) : base(main) => Build();

    /// <summary>Raised when the preview has to be drawn again.</summary>
    public event Action? Changed;

    private AppSettings S => Services.Settings;
    private List<string> Items => S.OverlayItems ??= [.. OverlayLayout.Standard];

    public ObservableCollection<OverlayGroupRow> Groups { get; } = [];
    public RelayCommand ToggleCommand => _toggle ??= new RelayCommand(() => Main.ToggleOverlay());
    public string ToggleText => Loc.T(Main.OverlayVisible ? "overlay.hide" : "overlay.show");
    public void OnVisibleChanged() => Raise(nameof(ToggleText));

    // ---- what is shown ----
    public bool Has(string key) => Items.Contains(key);

    public void Toggle(string key, bool on)
    {
        if (on == Has(key)) return;
        if (on) Items.Add(key); else Items.Remove(key);
        Save();
    }

    public RelayCommand PresetCommand => _preset ??= new RelayCommand(p =>
    {
        var set = (p as string) switch { "minimal" => OverlayLayout.Minimal, "full" => OverlayLayout.Full, _ => OverlayLayout.Standard };
        // Sensors the user picked by hand are not part of any set and stay.
        S.OverlayItems = [.. set, .. Items.Where(i => i.StartsWith(OverlayLayout.Sensor, StringComparison.Ordinal))];
        foreach (var row in Groups.SelectMany(g => g.Items)) row.Refresh();
        Save();
    });

    private void Build()
    {
        Groups.Clear();
        foreach (string g in OverlayLayout.Order(S.OverlayOrder))
            Groups.Add(new(g, OverlayLayout.Groups.First(x => x.Group == g).Items.Select(i => new OverlayItemRow(i, Loc.T("overlay.item." + i), this)).ToList()));
    }

    // ---- order ----
    private void Move(object? parameter, int by)
    {
        if (parameter is not OverlayGroupRow row) return;
        int from = Groups.IndexOf(row), to = from + by;
        if (from < 0 || to < 0 || to >= Groups.Count) return;
        Groups.Move(from, to);
        S.OverlayOrder = Groups.Select(g => g.Key).ToList();
        Save();
        CommandManager.InvalidateRequerySuggested();
    }
    public RelayCommand UpCommand => _up ??= new RelayCommand(p => Move(p, -1), p => p is OverlayGroupRow r && Groups.IndexOf(r) > 0);
    public RelayCommand DownCommand => _down ??= new RelayCommand(p => Move(p, 1), p => p is OverlayGroupRow r && Groups.IndexOf(r) < Groups.Count - 1);

    // ---- any sensor ----
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Raise(nameof(Found)); } }

    private string TitleOf(string key)
    {
        var hub = Services.Hub;
        var m = hub.Metrics.FirstOrDefault(x => x.Key == key);
        return m is null ? key : $"{m.Name}  ·  {hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey}";
    }

    public List<OverlaySensor> Found => Filter.Trim().Length < 2 || !Services.Hub.IsOpen ? []
        : Services.Hub.Metrics.Where(m => !Has(OverlayLayout.Sensor + m.Key)).Select(m => new OverlaySensor(m.Key, TitleOf(m.Key)))
            .Where(s => Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => s.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase))).Take(8).ToList();

    public List<OverlaySensor> Sensors => Items.Where(i => i.StartsWith(OverlayLayout.Sensor, StringComparison.Ordinal)).Select(i => i[OverlayLayout.Sensor.Length..]).Select(k => new OverlaySensor(k, TitleOf(k))).ToList();
    public bool SensorsFull => Sensors.Count >= OverlayLayout.MaxSensors;

    public RelayCommand AddSensorCommand => _add ??= new RelayCommand(p =>
    {
        if (p is not OverlaySensor s || SensorsFull) return;
        Toggle(OverlayLayout.Sensor + s.Key, true);
        Filter = "";
        RaiseSensors();
    });
    public RelayCommand RemoveSensorCommand => _remove ??= new RelayCommand(p =>
    {
        if (p is not OverlaySensor s) return;
        Toggle(OverlayLayout.Sensor + s.Key, false);
        RaiseSensors();
    });
    private void RaiseSensors() { foreach (string p in new[] { nameof(Sensors), nameof(SensorsFull), nameof(Found) }) Raise(p); }

    // ---- look ----
    public int Corner { get => Math.Clamp(S.OverlayCorner, 0, 3); set { if (value < 0) return; S.OverlayCorner = value; Save(); Raise(); } }
    public string[] Corners => [Loc.T("overlay.corner.0"), Loc.T("overlay.corner.1"), Loc.T("overlay.corner.2"), Loc.T("overlay.corner.3")];
    /// <summary>0 = lines below each other, 1 = everything in one line.</summary>
    public int Shape { get => S.OverlayOneLine ? 1 : 0; set { if (value < 0) return; S.OverlayOneLine = value == 1; Save(); Raise(); } }
    // Moving the slider must not switch the growing off behind the back of the user.
    public double Scale { get => S.OverlayScale; set { S.OverlayAutoSize = S.OverlayGrows; S.OverlayScale = Math.Round(value, 1); Save(); Raise(); } }
    public bool Grows { get => S.OverlayGrows; set { S.OverlayAutoSize = value; Save(); Raise(); } }
    public double Opacity { get => S.OverlayOpacity; set { S.OverlayOpacity = Math.Round(value, 2); Save(); Raise(); } }
    public bool Colors { get => S.OverlayColors; set { S.OverlayColors = value; Save(); Raise(); } }
    public bool OnGame { get => S.OverlayOnGame; set { S.OverlayOnGame = value; Save(); Main.ApplyGameWatcher(); Raise(); } }

    private void Save()
    {
        S.Save();
        Main.ApplyOverlaySettings();
        Changed?.Invoke();
    }

    public override void OnShown() { RaiseSensors(); OnVisibleChanged(); }

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }
}
