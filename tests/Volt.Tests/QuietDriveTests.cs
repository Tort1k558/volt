using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class QuietDriveTests
{
    /// <summary>Fails when a new version of the library has renamed what Volt calls; Volt would silently go back to opening volumes.</summary>
    [Fact]
    public void The_library_still_has_the_parts_volt_calls() => Assert.True(QuietDrive.Possible);

    /// <summary>With the drives of the PC that runs the tests; without administrator rights there are none.</summary>
    [Fact]
    public void It_tells_the_same_as_the_library_itself()
    {
        var computer = new Computer { IsStorageEnabled = true };
        try
        {
            computer.Open();
            foreach (var drive in computer.Hardware.OfType<StorageDevice>())
            {
                drive.Update();
                var before = drive.Sensors.Where(s => s.Value is not null && s.SensorType is SensorType.Temperature or SensorType.Level or SensorType.Data).ToDictionary(s => s.Identifier.ToString(), s => s.Value!.Value);
                Assert.True(QuietDrive.Update(drive));
                foreach (var s in drive.Sensors.Where(s => before.ContainsKey(s.Identifier.ToString())))
                    Assert.InRange(s.Value ?? float.NaN, before[s.Identifier.ToString()] - 5, before[s.Identifier.ToString()] + 5);
            }
        }
        finally { computer.Close(); }
    }

    /// <summary>"The disc in drive C has been taken out", two hundred times: the library kept a handle for each.</summary>
    [Fact]
    public void Discs_that_come_and_go_leave_nothing_open()
    {
        var computer = new Computer { IsStorageEnabled = true };
        try
        {
            computer.Open();
            Assert.True(QuietDrive.StopListening());
            var window = (IntPtr)typeof(DiskInfoToolkit.StorageManager).GetField("_HiddenWindowHwnd", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
            Assert.Equal(System.Runtime.InteropServices.NativeLibrary.GetExport(System.Runtime.InteropServices.NativeLibrary.Load("user32.dll"), "DefWindowProcW"), GetWindowLongPtr(window, -4));
            int[] volume = [20, 2, 0, 1 << 2, 0]; // DEV_BROADCAST_VOLUME of drive C
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(volume, System.Runtime.InteropServices.GCHandleType.Pinned);
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            // Other tests run at the same time and open things as well. What the library kept, it kept every time.
            var more = new List<int>();
            while (more.Count < 3 && !more.Exists(m => m < 150))
            {
                me.Refresh();
                int before = me.HandleCount;
                for (int i = 0; i < 200; i++) SendMessage(window, 0x219, 0x8004, pinned.AddrOfPinnedObject()); // WM_DEVICECHANGE, DBT_DEVICEREMOVECOMPLETE
                Thread.Sleep(1500);
                me.Refresh();
                more.Add(me.HandleCount - before);
            }
            pinned.Free();
            Assert.True(more.Exists(m => m < 150), string.Join(", ", more));
        }
        finally { computer.Close(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
}
