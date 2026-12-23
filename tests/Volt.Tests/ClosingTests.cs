using Volt.Desktop;
using Volt.Desktop.Services;

namespace Volt.Tests;

public class ClosingTests
{
    private static AppSettings S(bool asked = false, bool toTray = false, bool tray = true, bool background = true, bool games = true) =>
        new() { CloseAsked = asked, CloseToTray = toTray, TrayIcon = tray, BackgroundRecording = background, AutoRecordGames = games };

    [Fact]
    public void The_question_comes_once_and_only_when_something_is_at_stake()
    {
        Assert.Equal(CloseAction.Ask, Closing.Decide(S(), exitRequested: false, asking: false));
        Assert.Equal(CloseAction.Close, Closing.Decide(S(asked: true), false, false));
        Assert.Equal(CloseAction.Hide, Closing.Decide(S(asked: true, toTray: true), false, false));
        Assert.Equal(CloseAction.Ask, Closing.Decide(S(background: false), false, false));
        Assert.Equal(CloseAction.Close, Closing.Decide(S(background: false, games: false), false, false)); // nothing would be missed
    }

    [Fact]
    public void Nobody_is_kept_from_closing()
    {
        Assert.Equal(CloseAction.Close, Closing.Decide(S(), exitRequested: false, asking: true)); // the cross for the second time
        Assert.Equal(CloseAction.Close, Closing.Decide(S(toTray: true), exitRequested: true, asking: false)); // "Exit" in the tray
        // Without an icon there would be no way back to a hidden window.
        Assert.Equal(CloseAction.Close, Closing.Decide(S(tray: false, toTray: true), false, false));
        Assert.Equal(CloseAction.Close, Closing.Decide(S(tray: false), false, false));
    }

    [Fact]
    public void Who_has_already_chosen_the_tray_is_not_asked() => Assert.Equal(CloseAction.Hide, Closing.Decide(S(toTray: true), false, false));
}
