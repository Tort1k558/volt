namespace Volt.Desktop.Services;

public enum CloseAction { Close, Hide, Ask }

/// <summary>What the cross of the window does.</summary>
public static class Closing
{
    /// <param name="exitRequested">"Exit" in the tray menu, an update or the end of Windows.</param>
    /// <param name="asking">The question is on the screen: the cross again means close.</param>
    public static CloseAction Decide(AppSettings s, bool exitRequested, bool asking)
    {
        if (exitRequested || asking || !s.TrayIcon) return CloseAction.Close;
        if (s.CloseToTray) return CloseAction.Hide;
        return !s.CloseAsked && (s.BackgroundRecording || s.AutoRecordGames) ? CloseAction.Ask : CloseAction.Close;
    }
}
