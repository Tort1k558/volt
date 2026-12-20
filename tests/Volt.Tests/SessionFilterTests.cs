using Volt.Core.Model;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class SessionFilterTests
{
    [Fact]
    public void Filter_matches_all_words_and_event_switch()
    {
        var a = new SessionItem(null!, new SessionInfo { Name = "CS2 new cooler", Note = "dx11", EventCount = 3, StartedUtc = DateTime.UtcNow });
        var b = new SessionItem(null!, new SessionInfo { Name = "Desktop", EventCount = 0, StartedUtc = DateTime.UtcNow });
        Assert.True(SessionsViewModel.Matches(a, "cs2 DX11", false));
        Assert.False(SessionsViewModel.Matches(a, "cs2 vulkan", false));
        Assert.True(SessionsViewModel.Matches(b, "", false));
        Assert.False(SessionsViewModel.Matches(b, "", true));
        Assert.True(SessionsViewModel.Matches(a, "", true));
    }
}
