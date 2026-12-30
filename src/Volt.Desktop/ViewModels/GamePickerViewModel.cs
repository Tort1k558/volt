using System.IO;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Desktop.ViewModels;

/// <param name="State">"now" = recorded at this moment, "game", "not" = the user has refused it, "" = not taken for a game.</param>
public sealed record GamePickRow(string Path, string State) : SpokenRecord
{
    public string Name => GameRules.NameOf(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string StateText => State.Length == 0 ? "" : Loc.T("picker.state." + State);
    public string Kind => State switch { "now" => "ok", "game" => "info", _ => "none" };
    public bool IsGame => State is "now" or "game";
    public bool IsNoGame => !IsGame;
}

/// <summary>
/// "My game was not noticed": the programs with a window, one click makes one of them a game. Before, the name of the file had to be
/// found out and typed into the settings.
/// </summary>
public sealed class GamePickerViewModel(MainViewModel main) : ObservableObject
{
    private bool _open, _example;
    private int _ticks;
    private RelayCommand? _toggle, _game, _notGame;

    public bool IsOpen { get => _open; private set => Set(ref _open, value); }
    public IReadOnlyList<GamePickRow> Rows { get; private set; } = [];
    public bool IsEmpty => Rows.Count == 0;

    public RelayCommand ToggleCommand => _toggle ??= new RelayCommand(() => { if (IsOpen) IsOpen = false; else Open(); });
    public RelayCommand GameCommand => _game ??= new RelayCommand(p => { if (p is GamePickRow row) Say(row, game: true); });
    public RelayCommand NotGameCommand => _notGame ??= new RelayCommand(p => { if (p is GamePickRow row) Say(row, game: false); });

    public void Open()
    {
        IsOpen = true;
        _ = RefreshAsync();
    }

    /// <summary>The game is started while the list is open.</summary>
    public void Tick() { if (IsOpen && ++_ticks % 3 == 0) _ = RefreshAsync(); }

    private void Say(GamePickRow row, bool game)
    {
        var settings = main.Services.Settings;
        string name = GameRules.GameName(row.Path);
        if (game) settings.CallGame(row.Name, name); else settings.CallNoGame(row.Name);
        settings.Save();
        main.OnGamesNamed();
        main.ShowBanner(Loc.F(!game ? "picker.refused" : !main.Services.Elevated ? "picker.added.noAdmin" : main.IsRecording ? "picker.added.later" : "picker.added", name));
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_example) return;
        var settings = main.Services.Settings;
        var (own, not) = (settings.ExtraGames, settings.NotGames);
        int? now = main.IsRecording ? main.FollowedGame : null;
        try
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var programs = await Task.Run(() => (All: GameWatcher.Programs(), List: GameRules.WindowsList()));
            Fill(StatesOf(programs.All, own, not, programs.List, now, windows));
        }
        catch (Exception) { /* the next look */ }
    }

    internal static List<GamePickRow> StatesOf(List<WindowedProgram> programs, IReadOnlyCollection<string> own, IReadOnlyCollection<string> not, IReadOnlySet<string> windowsList, int? now, string windowsFolder)
    {
        string? recorded = programs.Where(p => p.Pid == now).Select(p => p.Path).FirstOrDefault();
        return GameRules.Candidates(programs, windowsFolder)
            // After Alt+Tab a full-screen game is minimised; what it is does not depend on that.
            .Select(p => new GamePickRow(p.Path, p.Path.Equals(recorded, StringComparison.OrdinalIgnoreCase) ? "now"
                : GameRules.IsGame(p with { Large = true }, own, windowsList, not) ? "game" : GameRules.Refused(p.Path, not) ? "not" : ""))
            .OrderBy(r => r.State == "now" ? 0 : r.State == "game" ? 1 : 2).ToList();
    }

    private void Fill(List<GamePickRow> rows)
    {
        if (rows.SequenceEqual(Rows)) return; // a button must not vanish under the mouse
        Rows = rows;
        Raise(nameof(Rows));
        Raise(nameof(IsEmpty));
    }

    /// <summary>Made-up programs, for design checks.</summary>
    internal void ShowExample()
    {
        _example = true;
        IsOpen = true;
        Fill([new(@"D:\SteamLibrary\steamapps\common\Night Racer\bin\NightRacer.exe", "now"), new(@"E:\Games\Old Adventure\adventure.exe", ""),
            new(@"C:\Program Files\Photo Editor With A Long Name\Application\photoeditor.exe", ""), new(@"C:\Tools\Mod Manager\modmanager.exe", "not")]);
    }
}
