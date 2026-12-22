using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Volt.Windows.Optimization;

namespace Volt.Windows.Space;

/// <summary>
/// Docker and WSL keep everything in one virtual disk file that grows but never shrinks by itself. Compacting returns
/// the blocks that are already free inside; it deletes no data.
/// </summary>
public static class VirtualDisk
{
    /// <summary>True while a program (the WSL virtual machine, Docker) holds the file open.</summary>
    public static bool InUse(string path)
    {
        try { using var s = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public static bool DockerRunning()
    {
        foreach (string name in new[] { "Docker Desktop", "com.docker.backend" })
        {
            var found = Process.GetProcessesByName(name);
            foreach (var p in found) p.Dispose();
            if (found.Length > 0) return true;
        }
        return false;
    }

    /// <summary>Stops every WSL distribution, waits for the disk to be released and compacts it. Returns the freed bytes.</summary>
    public static long StopWslAndCompact(string path, CancellationToken token)
    {
        Shell.Run("wsl.exe", "--shutdown", throwOnError: false);
        for (int i = 0; i < 60 && InUse(path); i++)
        {
            token.ThrowIfCancellationRequested();
            Thread.Sleep(500);
        }
        if (InUse(path)) throw new MoveException("diskBusy");
        return Compact(path);
    }

    public static long Compact(string path)
    {
        long before = new FileInfo(path).Length;
        var type = new StorageType { DeviceId = 0, VendorId = new Guid("EC984AEC-A0F9-47e9-901F-71415A66345B") };
        const uint metaOperations = 0x00200000;
        int error = OpenVirtualDisk(ref type, path, metaOperations, 0, IntPtr.Zero, out var handle);
        using (handle)
        {
            if (error == 0) error = CompactVirtualDisk(handle, 0, IntPtr.Zero, IntPtr.Zero);
        }
        if (error != 0) throw new Win32Exception(error);
        return Math.Max(0, before - new FileInfo(path).Length);
    }

    /// <summary>Bytes of Docker build cache that no image uses; null when Docker does not answer.</summary>
    public static long? DockerBuildCache()
    {
        try
        {
            if (!DockerRunning()) return null;
            string output = Shell.Run("docker.exe", "system df --format \"{{.Type}}|{{.Reclaimable}}\"", throwOnError: false, timeoutMs: 20_000);
            foreach (string line in output.Split('\n'))
            {
                var parts = line.Trim().Split('|');
                if (parts.Length == 2 && parts[0].Equals("Build Cache", StringComparison.OrdinalIgnoreCase)) return ParseSize(parts[1]);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or TimeoutException or InvalidOperationException) { }
        return null;
    }

    public static void ClearDockerBuildCache() => Shell.Run("docker.exe", "builder prune -f", timeoutMs: 600_000);

    /// <summary>Docker's decimal sizes: "14.75GB", "647.2kB (3%)".</summary>
    internal static long? ParseSize(string text)
    {
        text = text.Trim();
        int split = 0;
        while (split < text.Length && (char.IsAsciiDigit(text[split]) || text[split] == '.')) split++;
        if (!double.TryParse(text[..split], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)) return null;
        double unit = text[split..].TrimStart().Split([' ', '('])[0].ToUpperInvariant() switch { "B" => 1, "KB" => 1e3, "MB" => 1e6, "GB" => 1e9, "TB" => 1e12, _ => double.NaN };
        return double.IsNaN(unit) ? null : (long)(value * unit);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StorageType
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode)]
    private static extern int OpenVirtualDisk(ref StorageType type, string path, uint access, uint flags, IntPtr parameters, out SafeFileHandle handle);
    [DllImport("virtdisk.dll")]
    private static extern int CompactVirtualDisk(SafeFileHandle handle, uint flags, IntPtr parameters, IntPtr overlapped);
}
