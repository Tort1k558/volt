using System.IO;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Space;

namespace Volt.Desktop.ViewModels;

/// <summary>"The file is open in another program" - in which?</summary>
public sealed class HoldersPanel : ObservableObject
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private readonly Func<bool> _elevated;
    private bool _busy;
    private string _title = "", _text = "";

    public HoldersPanel(Func<bool> elevated)
    {
        _elevated = elevated;
        FileCommand = new RelayCommand(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("hold.title"), DereferenceLinks = false, CheckFileExists = true, ValidateNames = true };
            if (dialog.ShowDialog() == true) _ = AskAsync(dialog.FileName);
        }, () => !Busy);
        FolderCommand = new RelayCommand(() =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("hold.title") };
            if (dialog.ShowDialog() == true) _ = AskAsync(dialog.FolderName);
        }, () => !Busy);
    }

    public RelayCommand FileCommand { get; }
    public RelayCommand FolderCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public string Title { get => _title.Length > 0 ? _title : Loc.T("hold.title"); private set { _title = value; Raise(); } }
    public string Text { get => _title.Length > 0 ? _text : Loc.T("hold.text"); private set { _text = value; Raise(); } }

    internal async Task AskAsync(string path)
    {
        if (Busy) return;
        Busy = true;
        Title = Loc.T("hold.looking");
        Text = path;
        try
        {
            var (report, names) = await Task.Run(() =>
            {
                var r = FileHolders.Who(path, Limit);
                return (r, r.Holders.Take(4).Select(h => NameOf(h)).Distinct().ToList());
            });
            (string title, string text) = Tell(report, names, _elevated());
            Title = title;
            Text = text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Title = Loc.F("opt.failed", ex.Message); Text = path; }
        finally { Busy = false; }
    }

    private static string NameOf(FileHolder h)
    {
        if (h.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) && Volt.Windows.Inventory.BusyWatch.ServicesIn(h.Pid) is { Length: > 0 } services) return services;
        return h.Name.Length > 0 ? FreezeReport.Friendly(Volt.Windows.ProgramNames.ShownFile(h.Pid, h.Name)) : "PID " + h.Pid;
    }

    internal static (string Title, string Text) Tell(HolderReport r, IReadOnlyList<string> names, bool elevated)
    {
        bool Is(string name) => r.Holders.Any(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var lines = new List<string>();
        if (r.Holders.Count > 0)
        {
            lines.Add(Loc.F("hold.found.text", r.Holders[0].Example));
            if (Is("explorer.exe")) lines.Add(Loc.T("hold.explorer"));
            if (Is("System")) lines.Add(Loc.T("hold.system"));
            return (Loc.F("hold.found", string.Join(", ", names)), string.Join("\n", lines));
        }
        if (r.Refused > 0 && !elevated) lines.Add(Loc.F("hold.refused", r.Refused));
        if (!r.Complete) lines.Add(Loc.F("hold.partly", r.Looked));
        bool sure = r.Refused == 0 && r.Complete;
        if (lines.Count == 0) lines.Add(Loc.T("hold.none.text"));
        return (Loc.T(sure ? "hold.none" : "hold.unknown"), string.Join("\n", lines));
    }
}
