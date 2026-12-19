using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <summary>NVMe "SMART / Health Information" log page (log id 02h), as defined by the NVMe specification.</summary>
public sealed record NvmeHealthLog(
    byte CriticalWarning, int TemperatureC, int AvailableSpare, int SpareThreshold, int PercentageUsed,
    double DataReadTB, double DataWrittenTB, long PowerCycles, long PowerOnHours, long UnsafeShutdowns,
    long MediaErrors, long ErrorLogEntries, long WarningTempMinutes, long CriticalTempMinutes)
{
    public bool HasCriticalWarning => CriticalWarning != 0;
}

/// <summary>Reads the NVMe health log through IOCTL_STORAGE_QUERY_PROPERTY (the inbox stornvme driver). Needs administrator rights.</summary>
public static class NvmeHealth
{
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const int StorageDeviceProtocolSpecificProperty = 50, PropertyStandardQuery = 0;
    private const int ProtocolTypeNvme = 3, NVMeDataTypeLogPage = 2;

    public static NvmeHealthLog? Read(int diskNumber)
    {
        using var handle = CreateFile($@"\\.\PhysicalDrive{diskNumber}", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        // STORAGE_PROPERTY_QUERY (8 bytes) + STORAGE_PROTOCOL_SPECIFIC_DATA (40 bytes) + 512-byte log buffer.
        const int headerSize = 8, protocolSize = 40, logSize = 512;
        int size = headerSize + protocolSize + logSize;
        var buffer = new byte[size];
        BitConverter.GetBytes(StorageDeviceProtocolSpecificProperty).CopyTo(buffer, 0);
        BitConverter.GetBytes(PropertyStandardQuery).CopyTo(buffer, 4);
        int p = headerSize;
        BitConverter.GetBytes(ProtocolTypeNvme).CopyTo(buffer, p);          // ProtocolType
        BitConverter.GetBytes(NVMeDataTypeLogPage).CopyTo(buffer, p + 4);   // DataType
        BitConverter.GetBytes(2).CopyTo(buffer, p + 8);                     // ProtocolDataRequestValue: log page 02h
        BitConverter.GetBytes(0).CopyTo(buffer, p + 12);                    // ProtocolDataRequestSubValue
        BitConverter.GetBytes(protocolSize).CopyTo(buffer, p + 16);         // ProtocolDataOffset (from the protocol structure)
        BitConverter.GetBytes(logSize).CopyTo(buffer, p + 20);              // ProtocolDataLength
        if (!DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, buffer, size, buffer, size, out _, IntPtr.Zero)) return null;
        return Parse(buffer[(headerSize + protocolSize)..]);
    }

    internal static NvmeHealthLog Parse(byte[] log)
    {
        double U128(int offset) => BitConverter.ToUInt64(log, offset) + BitConverter.ToUInt64(log, offset + 8) * 18446744073709551616.0;
        // Data units are 1000 × 512 bytes.
        double DataTb(int offset) => U128(offset) * 512_000 / 1e12;
        long Count(int offset) => (long)Math.Min(long.MaxValue, U128(offset));
        int kelvin = BitConverter.ToUInt16(log, 1);
        return new NvmeHealthLog(log[0], kelvin > 0 ? kelvin - 273 : 0, log[3], log[4], log[5],
            DataTb(32), DataTb(48), Count(112), Count(128), Count(144), Count(160), Count(176),
            BitConverter.ToUInt32(log, 192), BitConverter.ToUInt32(log, 196));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuffer, int inSize, byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);
}
