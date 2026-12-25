using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class UsefulKeysTests
{
    [Theory]
    [InlineData(false, false, true, false, false, false)] // in the tray: both belong to other programs
    [InlineData(true, false, true, false, true, false)]
    [InlineData(false, false, true, true, false, true)]
    [InlineData(false, true, true, false, false, true)] // it must be possible to close it again
    [InlineData(false, false, false, false, false, true)] // Volt does not look for games and cannot know
    public void Keys_are_taken_only_while_they_are_of_use(bool recording, bool overlay, bool watches, bool game, bool marker, bool show) =>
        Assert.Equal((marker, show), MainViewModel.UsefulKeys(recording, overlay, watches, game));
}
