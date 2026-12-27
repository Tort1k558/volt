using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Volt.Windows;

/// <summary>
/// Somebody without administrator rights enters the password of another account, and from then on Volt runs as that other person:
/// the settings of Windows, the startup programs, the temporary files and the recordings are theirs, not those of whoever sits
/// at the PC. Nothing goes wrong visibly, so it has to be said.
/// </summary>
public static class SessionAccount
{
    /// <summary>The account Volt runs under when somebody else is signed in at this desktop; null when all is as usual or nobody can tell.</summary>
    public static string? Stranger()
    {
        try
        {
            using var own = WindowsIdentity.GetCurrent();
            if (own.User is not { } user || own.IsSystem) return null;
            string name = Ask(5), domain = Ask(7); // WTSUserName, WTSDomainName
            if (name.Length == 0) return null;
            return Differs(user, name, domain, (n, d) => (SecurityIdentifier)new NTAccount(d, n).Translate(typeof(SecurityIdentifier))) ? own.Name[(own.Name.LastIndexOf('\\') + 1)..] : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Names alone may be written in several ways, so the identifiers are compared. Without an answer nothing is claimed.</summary>
    internal static bool Differs(SecurityIdentifier own, string name, string domain, Func<string, string, SecurityIdentifier> find)
    {
        try { return !find(name, domain).Equals(own); }
        catch (IdentityNotMappedException) { return false; }
    }

    private static string Ask(int what)
    {
        const int thisSession = -1;
        if (!WTSQuerySessionInformation(IntPtr.Zero, thisSession, what, out IntPtr text, out _)) return "";
        try { return Marshal.PtrToStringUni(text) ?? ""; }
        finally { WTSFreeMemory(text); }
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr text, out int bytes);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
