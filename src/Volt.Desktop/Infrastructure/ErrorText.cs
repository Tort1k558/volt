using System.Management;
using System.Runtime.InteropServices;

namespace Volt.Desktop.Infrastructure;

/// <summary>Words for errors of Windows that say nothing to most people.</summary>
internal static class ErrorText
{
    private const int ServiceDisabled = unchecked((int)0x80070422);

    public static string Of(Exception ex) => IsManagement(ex) ? Loc.T("error.wmi") : ex.Message;

    internal static bool IsManagement(Exception ex) => ex is ManagementException || ex is COMException && ex.HResult == ServiceDisabled;
}
