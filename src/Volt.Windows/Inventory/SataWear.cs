using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <summary>
/// How far a SATA SSD is worn, from the page the ATA standard has for it (device statistics, "percentage used endurance indicator"). The
/// numbered SMART counters are no replacement: each maker counts in another direction there, and other programs have called healthy
/// drives dying because of it. Only read; administrator rights are needed.
/// </summary>
internal static class SataWear
{
    private const uint PassThrough = 0x0004D02C;
    private const byte Directory = 0, Statistics = 4, SolidState = 7;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuffer, int inSize, byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

    private static SafeFileHandle Open(int disk) => CreateFile($@"\\.\PhysicalDrive{disk}", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

    /// <summary>What a SATA drive tells about itself (IDENTIFY DEVICE), 512 bytes. It contains the serial number: nobody may keep it.</summary>
    public static byte[]? Identity(int disk)
    {
        using var drive = Open(disk);
        return drive.IsInvalid ? null : Send(drive, 0xEC, 0, 0, longCommand: false);
    }

    /// <returns>Percent used; it may go beyond 100. Null when the drive has no such page or does not fill it.</returns>
    public static int? Read(int disk)
    {
        using var drive = Open(disk);
        if (drive.IsInvalid) return null;
        // First what there is: a drive is not asked for a page it does not have.
        return Log(drive, Directory, 0) is { } list && Has(list) && Log(drive, Statistics, SolidState) is { } page ? Used(page) : null;
    }

    /// <summary>The list of logs holds the number of pages of each, two bytes by its address.</summary>
    internal static bool Has(ReadOnlySpan<byte> list) => list.Length >= 512 && BinaryPrimitives.ReadUInt16LittleEndian(list[(Statistics * 2)..]) is > SolidState and < 0x100;

    internal static int? Used(ReadOnlySpan<byte> page)
    {
        const byte supported = 0x80, valid = 0x40;
        // The page repeats its own number; the value stands in the first byte of its second entry and what it is worth in the last.
        return page.Length >= 512 && page[2] == SolidState && (page[15] & (supported | valid)) == (supported | valid) ? page[8] : null;
    }

    /// <summary>READ LOG EXT, one page of 512 bytes.</summary>
    private static byte[]? Log(SafeFileHandle drive, byte log, byte page) => Send(drive, 0x2F, log, page, longCommand: true);

    /// <summary>A command that answers with one sector.</summary>
    private static byte[]? Send(SafeFileHandle drive, byte command, byte low, byte middle, bool longCommand)
    {
        const int header = 48;
        var b = new byte[header + 512];
        BitConverter.GetBytes((ushort)header).CopyTo(b, 0);
        BitConverter.GetBytes((ushort)(longCommand ? 0x0B : 0x03)).CopyTo(b, 2);  // ready, data comes in, 48-bit command
        BitConverter.GetBytes(512).CopyTo(b, 8);
        BitConverter.GetBytes(3).CopyTo(b, 12);            // seconds
        BitConverter.GetBytes((long)header).CopyTo(b, 24);
        (b[41], b[42], b[43], b[45], b[46]) = (1, low, middle, 0xA0, command);
        const int error = 0x01;
        return DeviceIoControl(drive, PassThrough, b, b.Length, b, b.Length, out int got, IntPtr.Zero) && got >= b.Length && (b[46] & error) == 0 ? b[header..] : null;
    }
}
