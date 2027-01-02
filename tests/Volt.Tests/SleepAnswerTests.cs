using System.Runtime.CompilerServices;
using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class SleepAnswerTests
{
    /// <summary>Two answers about sleep lead into the BIOS. Whoever changes something there without the key of BitLocker may lose everything.</summary>
    [Theory]
    [InlineData("unable", true)]
    [InlineData("died", true)]
    [InlineData("blind", false)]
    [InlineData("never", false)]
    [InlineData("fine", false)]
    public void Who_is_sent_into_the_BIOS_is_told_of_the_key(string answer, bool told)
    {
        var page = new TroubleViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
        var s = new SleepState { KeptBy = [], AfterMinutes = answer == "never" ? 0 : 30, CanSleep = answer != "unable", Died = answer == "died" ? 2 : 0, Blind = answer == "blind" ? 2 : 0 };
        try
        {
            foreach (bool locked in new[] { true, false })
            {
                DriveEncryption.Assumed = locked;
                page.ShowSleep(s);
                Assert.Equal(answer is "died" or "blind" ? Loc.F("trouble.sleep." + answer, 2) : Loc.T("trouble.sleep." + answer), page.Title);
                Assert.StartsWith(Loc.T($"trouble.sleep.{answer}.step"), page.Text);
                Assert.Equal(told && locked, page.Text.Contains(Loc.T("bios.bitlocker"), StringComparison.Ordinal));
            }
        }
        finally { DriveEncryption.Assumed = null; }
    }
}
