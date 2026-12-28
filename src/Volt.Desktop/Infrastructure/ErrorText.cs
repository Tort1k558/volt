using System.Management;
using System.Net.Http;
using System.Runtime.InteropServices;

namespace Volt.Desktop.Infrastructure;

/// <summary>Words for errors of Windows that say nothing to most people.</summary>
internal static class ErrorText
{
    private const int ServiceDisabled = unchecked((int)0x80070422);

    public static string Of(Exception ex) => ex switch
    {
        _ when IsManagement(ex) => Loc.T("error.wmi"),
        HttpRequestException { StatusCode: { } code } => Loc.F("error.site", (int)code),
        _ when IsNetwork(ex) => Loc.T("error.noAnswer"),
        _ => ex.Message,
    };

    /// <summary>
    /// The site could not be reached. Windows Update has numbers of its own for that: 0x80244xxx, and those of the internet functions
    /// of Windows, 0x80072Exx and 0x80072Fxx.
    /// </summary>
    internal static bool IsNetwork(Exception ex) => ex is HttpRequestException or HttpIOException or TaskCanceledException or TimeoutException or System.Net.Sockets.SocketException
        || ex is COMException && (uint)ex.HResult is (>= 0x80244000 and <= 0x80244FFF) or (>= 0x80072E00 and <= 0x80072FFF);

    internal static bool IsManagement(Exception ex) => ex is ManagementException || ex is COMException && ex.HResult == ServiceDisabled;
}
