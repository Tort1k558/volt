using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0x5600, OverlayHotkeyId = 0x5601;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    private HwndSource? _source;
    private bool _hotkeyRegistered;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateLayoutMode();
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => UnregisterHotkey();
        // Ctrl+1…9 in the preview phase, so lists and text boxes cannot swallow it.
        PreviewKeyDown += (_, e) =>
        {
            if (Vm is null || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            int n = e.Key is >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D9 ? e.Key - System.Windows.Input.Key.D0
                : e.Key is >= System.Windows.Input.Key.NumPad1 and <= System.Windows.Input.Key.NumPad9 ? e.Key - System.Windows.Input.Key.NumPad0 : 0;
            if (n == 0) return;
            Vm.GoToCommand.Execute(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            e.Handled = true;
        };
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.Search.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ViewModels.SearchViewModel.IsOpen) && vm.Search.IsOpen)
                    Dispatcher.BeginInvoke(() => { SearchBox.Focus(); SearchBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
            };
        };
        Closing += (_, e) =>
        {
            // "Close to tray": the window hides and recording/background capture continue until Exit is chosen.
            if (!ExitRequested && Vm is { } vm && vm.Services.Settings.CloseToTray && vm.Services.Settings.TrayIcon)
            {
                e.Cancel = true;
                Hide();
                vm.Tray?.Notify(Infrastructure.Loc.T("tray.hidden"));
            }
        };
    }

    private void OnSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case System.Windows.Input.Key.Down: vm.Search.Move(1); SearchResults.ScrollIntoView(vm.Search.Selected); e.Handled = true; break;
            case System.Windows.Input.Key.Up: vm.Search.Move(-1); SearchResults.ScrollIntoView(vm.Search.Selected); e.Handled = true; break;
            case System.Windows.Input.Key.Enter: vm.Search.RunCommand.Execute(null); e.Handled = true; break;
            case System.Windows.Input.Key.Escape: vm.Search.IsOpen = false; e.Handled = true; break;
        }
    }

    private void OnSearchDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => Vm?.Search.RunCommand.Execute(null);
    private void OnSearchBackdrop(object sender, System.Windows.Input.MouseButtonEventArgs e) { if (Vm is { } vm) vm.Search.IsOpen = false; }
    private void OnSearchPanelClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => e.Handled = true;

    /// <summary>Set by the tray menu so that closing really exits.</summary>
    public bool ExitRequested { get; set; }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>On a narrow window (e.g. 1280×720 at 200 %) the sidebar shrinks to icons.</summary>
    private void UpdateLayoutMode()
    {
        if (Vm is null) return;
        bool compact = ActualWidth < 900;
        Vm.CompactNav = compact;
        Sidebar.Width = compact ? 64 : 216;
        AppName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        // In compact mode recording is controlled from the overview page and with Ctrl+R / Ctrl+M.
        RecordPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(WndProc);
        if (Vm is { } vm)
        {
            if (vm.Services.Settings.MarkerHotkey) RegisterHotkey();
            vm.Settings.HotkeyChanged += on => { if (on) RegisterHotkey(); else UnregisterHotkey(); };
        }
        UpdateLayoutMode();
    }

    /// <summary>Ctrl+Alt+M places a marker while recording, even when a game has focus.</summary>
    private void RegisterHotkey()
    {
        if (_hotkeyRegistered || _source is null) return;
        _hotkeyRegistered = RegisterHotKey(_source.Handle, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x4D);
        RegisterHotKey(_source.Handle, OverlayHotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x4F); // Ctrl+Alt+O
    }

    private void UnregisterHotkey()
    {
        if (!_hotkeyRegistered || _source is null) return;
        UnregisterHotKey(_source.Handle, HotkeyId);
        UnregisterHotKey(_source.Handle, OverlayHotkeyId);
        _hotkeyRegistered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            Vm?.AddMarker();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == OverlayHotkeyId)
        {
            Vm?.ToggleOverlay();
            handled = true;
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
