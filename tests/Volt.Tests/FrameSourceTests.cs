using System.Diagnostics;
using Volt.Windows.Frames;

namespace Volt.Tests;

public class FrameSourceTests
{
    [Fact]
    public void The_name_of_a_game_survives_its_end()
    {
        using var capture = new PresentMonCapture();
        using var source = new FrameSource(capture);
        using var game = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        source.Follow(game.Id);
        game.Kill();
        game.WaitForExit();
        Assert.Equal("ping", source.CurrentTargetName, ignoreCase: true);
    }

    [Fact]
    public void A_process_nobody_has_seen_alive_has_no_name()
    {
        using var capture = new PresentMonCapture();
        using var source = new FrameSource(capture);
        source.Follow(int.MaxValue - 1);
        Assert.Null(source.CurrentTargetName);
    }
}
