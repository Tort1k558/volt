using Volt.Windows.Inventory;

namespace Volt.Tests;

public class PatientQueryTests
{
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void Whoever_stays_silent_is_asked_once_more_and_longer(bool answers, int asked)
    {
        var patience = new List<double>();
        PatientQuery.Ask(t => { patience.Add(t.TotalSeconds); return answers; });
        Assert.Equal(asked, patience.Count);
        Assert.True(patience.SequenceEqual(patience.Order()) && patience.Distinct().Count() == asked);
    }

    [Fact]
    public void Windows_answers()
    {
        int n = 0;
        PatientQuery.Run(@"\\.\root\cimv2", "SELECT Caption FROM Win32_OperatingSystem", _ => n++);
        Assert.Equal(1, n);
    }
}
