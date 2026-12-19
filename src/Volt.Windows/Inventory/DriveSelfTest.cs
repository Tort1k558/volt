using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

public enum SelfTestKind { Short = 1, Extended = 2 }

/// <summary>State of the drive's built-in self-test as the drive itself reports it.</summary>
public sealed record SelfTestStatus(bool Running, int ProgressPercent, string LastResult, int? LastResultCode, SelfTestKind? LastKind, long? LastPowerOnHours);

/// <summary>
/// Starts and reads the self-test that drives run by themselves (they read their own surface and electronics; no data
/// is written). SATA: SMART EXECUTE OFF-LINE IMMEDIATE. NVMe: Device Self-test (admin command 14h) and log page 06h.
/// Administrator rights are required; the drive stays usable while the test runs.
/// </summary>
public static class DriveSelfTest
{
    private const uint SMART_SEND_DRIVE_COMMAND = 0x0007C084, SMART_RCV_DRIVE_DATA = 0x0007C088;
    private const uint IOCTL_STORAGE_PROTOCOL_COMMAND = 0x002DD3C0, IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400, IOCTL_ATA_PASS_THROUGH = 0x0004D02C;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuffer, int inSize, byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

    private static SafeFileHandle Open(int disk)
    {
        var h = CreateFile($@"\\.\PhysicalDrive{disk}", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new UnauthorizedAccessException($"PhysicalDrive{disk}: error {Marshal.GetLastWin32Error()}");
        return h;
    }

    // ---- SATA (ATA SMART) ----

    /// <summary>SENDCMDINPARAMS (packed, 33 bytes) for a SMART command.</summary>
    private static byte[] SmartCommand(byte feature, byte sectorNumber, int bufferSize)
    {
        var b = new byte[32 + Math.Max(1, bufferSize)];
        BitConverter.GetBytes(bufferSize).CopyTo(b, 0);  // cBufferSize
        b[4] = feature;                                  // bFeaturesReg
        b[5] = 1;                                        // bSectorCountReg
        b[6] = sectorNumber;                             // bSectorNumberReg
        b[7] = 0x4F;                                     // bCylLowReg  (SMART signature)
        b[8] = 0xC2;                                     // bCylHighReg
        b[9] = 0xA0;                                     // bDriveHeadReg
        b[10] = 0xB0;                                    // bCommandReg: SMART
        return b;
    }

    public static void StartSata(int disk, SelfTestKind kind)
    {
        using var h = Open(disk);
        var input = SmartCommand(0xD4, (byte)kind, 0);
        var output = new byte[16 + 512];
        if (!DeviceIoControl(h, SMART_SEND_DRIVE_COMMAND, input, 32, output, output.Length, out _, IntPtr.Zero))
            throw new InvalidOperationException($"SMART self-test start failed (error {Marshal.GetLastWin32Error()}).");
    }

    /// <summary>Reads the 512-byte SMART data block (feature D0h).</summary>
    public static byte[] ReadSataSmart(int disk)
    {
        using var h = Open(disk);
        var input = SmartCommand(0xD0, 1, 512);
        var output = new byte[16 + 512];
        if (!DeviceIoControl(h, SMART_RCV_DRIVE_DATA, input, 32, output, output.Length, out _, IntPtr.Zero))
            throw new InvalidOperationException($"SMART read failed (error {Marshal.GetLastWin32Error()}).");
        return output[16..];
    }

    /// <summary>SMART self-test log (log address 06h, SMART READ LOG feature D5h).</summary>
    public static byte[]? ReadSataLog(int disk)
    {
        try
        {
            using var h = Open(disk);
            var input = SmartCommand(0xD5, 0x06, 512);
            var output = new byte[16 + 512];
            if (DeviceIoControl(h, SMART_RCV_DRIVE_DATA, input, 32, output, output.Length, out _, IntPtr.Zero)) return output[16..];
            // Many AHCI drivers only allow READ DATA through the legacy SMART IOCTL; use ATA pass-through instead.
            const int header = 48;
            var b = new byte[header + 512];
            BitConverter.GetBytes((ushort)header).CopyTo(b, 0);   // Length = sizeof(ATA_PASS_THROUGH_EX)
            BitConverter.GetBytes((ushort)0x03).CopyTo(b, 2);     // ATA_FLAGS_DRDY_REQUIRED | ATA_FLAGS_DATA_IN
            BitConverter.GetBytes(512).CopyTo(b, 8);              // DataTransferLength
            BitConverter.GetBytes(10).CopyTo(b, 12);              // TimeOutValue, s
            BitConverter.GetBytes((long)header).CopyTo(b, 24);    // DataBufferOffset
            b[40] = 0xD5; b[41] = 1; b[42] = 0x06; b[43] = 0x4F; b[44] = 0xC2; b[45] = 0xA0; b[46] = 0xB0; // CurrentTaskFile
            return DeviceIoControl(h, IOCTL_ATA_PASS_THROUGH, b, b.Length, b, b.Length, out _, IntPtr.Zero) ? b[header..] : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Combines the current status (SMART data byte 363) with the most recent self-test log entry: 21 entries of
    /// 24 bytes from offset 2; byte 508 is the 1-based index of the newest entry.
    /// </summary>
    internal static SelfTestStatus ParseSata(byte[] smart, byte[]? log)
    {
        var status = ParseSataStatus(smart);
        if (log is null || log.Length < 512 || status.Running) return status;
        int index = log[508];
        if (index is < 1 or > 21) return status with { LastResult = "none", LastResultCode = null };
        int o = 2 + (index - 1) * 24;
        int type = log[o] & 0x7F;
        int result = log[o + 1] >> 4;
        long hours = BitConverter.ToUInt16(log, o + 2);
        SelfTestKind? kind = type switch { 1 => SelfTestKind.Short, 2 => SelfTestKind.Extended, _ => null };
        return status with { LastResult = SataResult(result) == "passed-or-none" ? "passed" : SataResult(result), LastResultCode = result, LastKind = kind, LastPowerOnHours = hours };
    }

    /// <summary>Byte 363 of the SMART data: high nibble = status, low nibble = remaining work in tens of percent.</summary>
    internal static SelfTestStatus ParseSataStatus(byte[] smart)
    {
        int value = smart[363];
        int status = value >> 4, remaining = value & 0x0F;
        bool running = status == 0x0F;
        return new SelfTestStatus(running, running ? Math.Clamp(100 - remaining * 10, 0, 100) : 100, SataResult(status), running ? null : status, null, null);
    }

    public static string SataResult(int status) => status switch
    {
        // SMART defines 0 as "the last self-test passed, or no self-test has ever been run".
        0 => "passed-or-none", 1 => "aborted", 2 => "interrupted", 3 => "fatal", 4 => "failed-unknown", 5 => "failed-electrical",
        6 => "failed-servo", 7 => "failed-read", 8 => "failed-handling", 15 => "running", _ => "unknown",
    };

    // ---- NVMe ----

    public static void StartNvme(int disk, SelfTestKind kind)
    {
        using var h = Open(disk);
        const int header = 80, command = 64;
        var b = new byte[header + command];
        BitConverter.GetBytes(1).CopyTo(b, 0);            // Version
        BitConverter.GetBytes(84).CopyTo(b, 4);           // Length = sizeof(STORAGE_PROTOCOL_COMMAND)
        BitConverter.GetBytes(3).CopyTo(b, 8);            // ProtocolType = NVMe
        BitConverter.GetBytes(unchecked((int)0x80000000)).CopyTo(b, 12); // Flags = adapter request
        BitConverter.GetBytes(command).CopyTo(b, 24);     // CommandLength
        BitConverter.GetBytes(60).CopyTo(b, 40);          // TimeOutValue, seconds
        BitConverter.GetBytes(1).CopyTo(b, 56);           // CommandSpecific = admin command
        b[header] = 0x14;                                  // opcode: Device Self-test
        BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(b, header + 4); // NSID: controller and all namespaces
        BitConverter.GetBytes((uint)kind).CopyTo(b, header + 40); // CDW10: self-test code
        if (!DeviceIoControl(h, IOCTL_STORAGE_PROTOCOL_COMMAND, b, b.Length, b, b.Length, out _, IntPtr.Zero))
            throw new NotSupportedException($"The NVMe driver rejected the self-test command (error {Marshal.GetLastWin32Error()}).");
        int returnStatus = BitConverter.ToInt32(b, 16);
        if (returnStatus != 0 && returnStatus != 1) throw new NotSupportedException($"The drive rejected the self-test (status {returnStatus}).");
    }

    /// <summary>NVMe log page 06h (Device Self-test log), 564 bytes.</summary>
    public static byte[] ReadNvmeLog(int disk)
    {
        using var h = Open(disk);
        const int headerSize = 8, protocolSize = 40, logSize = 564;
        var buffer = new byte[headerSize + protocolSize + logSize];
        BitConverter.GetBytes(50).CopyTo(buffer, 0);  // StorageDeviceProtocolSpecificProperty
        BitConverter.GetBytes(0).CopyTo(buffer, 4);
        BitConverter.GetBytes(3).CopyTo(buffer, 8);   // NVMe
        BitConverter.GetBytes(2).CopyTo(buffer, 12);  // log page
        BitConverter.GetBytes(6).CopyTo(buffer, 16);  // 06h
        BitConverter.GetBytes(protocolSize).CopyTo(buffer, 24);
        BitConverter.GetBytes(logSize).CopyTo(buffer, 28);
        if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buffer, buffer.Length, buffer, buffer.Length, out _, IntPtr.Zero))
            throw new NotSupportedException($"Self-test log not available (error {Marshal.GetLastWin32Error()}).");
        return buffer[(headerSize + protocolSize)..];
    }

    internal static SelfTestStatus ParseNvmeLog(byte[] log)
    {
        int current = log[0] & 0x0F;
        bool running = current is 1 or 2;
        int progress = log[1] & 0x7F;
        // First result entry (most recent) at offset 4.
        int status = log[4];
        int result = status & 0x0F, code = status >> 4;
        // An unused entry has result Fh; an entry with self-test code 0 was never filled by the drive.
        bool hasResult = result != 0x0F && code is 1 or 2 or 0x0E;
        long poh = (long)BitConverter.ToUInt64(log, 4 + 4);
        return new SelfTestStatus(running, running ? progress : 100, hasResult ? NvmeResult(result) : "none", hasResult ? result : null,
            hasResult && code is 1 or 2 ? (SelfTestKind)code : null, hasResult ? poh : null);
    }

    public static string NvmeResult(int result) => result switch
    {
        0 => "passed", 1 => "aborted", 2 => "aborted", 3 => "aborted", 4 => "aborted", 5 => "failed-unknown",
        6 => "failed-unknown", 7 => "failed-read", 8 => "failed-unknown", 9 => "aborted", _ => "unknown",
    };

    public static void Start(DiskDetail disk, SelfTestKind kind)
    {
        if (disk.DiskNumber < 0) throw new InvalidOperationException("Unknown disk number.");
        if (disk.Interface == "NVMe") StartNvme(disk.DiskNumber, kind);
        else StartSata(disk.DiskNumber, kind);
    }

    public static SelfTestStatus Read(DiskDetail disk) =>
        disk.Interface == "NVMe" ? ParseNvmeLog(ReadNvmeLog(disk.DiskNumber)) : ParseSata(ReadSataSmart(disk.DiskNumber), ReadSataLog(disk.DiskNumber));
}
