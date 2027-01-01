using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0x5600, OverlayHotkeyId = 0x5601, FreezeHotkeyId = 0x5602, RunHotkeyId = 0x5603;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    private HwndSource? _source;
    private readonly HashSet<int> _keys = [];

    public MainWindow()
    {
        InitializeComponent();
        _textSize = Services.TextSize.Read();
        (Width, Height) = (Math.Min(Width * _textSize, SystemParameters.WorkArea.Width), Math.Min(Height * _textSize, SystemParameters.WorkArea.Height));
        SizeChanged += (_, _) => UpdateLayoutMode();
        // It is changed in the settings of Windows, so Volt was in the background meanwhile.
        Activated += (_, _) => { if (Services.TextSize.Read() is var now && now != _textSize) SetTextSize(now); };
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => TakeKeys(false);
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
        var rest = new Services.TrayRest(() => !IsVisible && Vm is { IsRecording: false, GameRuns: false, LongWork: false });
        IsVisibleChanged += (_, _) => { if (!IsVisible) rest.Later(); };
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ViewModels.MainViewModel.AskClose) && !vm.AskClose) GiveFocusBack();
                // In a low window the entry may lie below the edge when a page is opened from elsewhere.
                if (e.PropertyName == nameof(ViewModels.MainViewModel.SelectedAbove) && vm.SelectedAbove is { } entry) Nav.ScrollIntoView(entry);
            };
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ViewModels.MainViewModel.IsRecording) && !vm.IsRecording) rest.Later(); };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ViewModels.MainViewModel.IsRecording)) UpdateLayoutMode(); };
            rest.Later(); // started into the tray
            vm.Search.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ViewModels.SearchViewModel.IsOpen)) return;
                if (!vm.Search.IsOpen) { GiveFocusBack(); return; }
                RememberFocus();
                Dispatcher.BeginInvoke(() => { SearchBox.Focus(); SearchBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
            };
        };
        Closing += (_, e) =>
        {
            if (Vm is not { } vm) return;
            var action = Services.Closing.Decide(vm.Services.Settings, ExitRequested, vm.AskClose);
            if (action == Services.CloseAction.Close) return;
            e.Cancel = true;
            if (action == Services.CloseAction.Hide) { Hide(); return; }
            if (!vm.AskClose) RememberFocus();
            vm.AskClose = true;
            Dispatcher.BeginInvoke(() => KeepButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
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
    private void OnCloseBackdrop(object sender, System.Windows.Input.MouseButtonEventArgs e) => Vm?.CloseAnswerCommand.Execute("");
    private void OnCloseKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        Vm?.CloseAnswerCommand.Execute("");
        e.Handled = true;
    }
    private void OnSearchPanelClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => e.Handled = true;

    /// <summary>Set by the tray menu so that closing really exits.</summary>
    public bool ExitRequested { get; set; }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private bool _collapseNavigation;

    private void ToggleNavigation(object sender, RoutedEventArgs e)
    {
        _collapseNavigation = !_collapseNavigation;
        UpdateLayoutMode();
    }

    private double _textSize = 1;

    /// <summary>The text size chosen in Windows, 1 to 2.25.</summary>
    internal void SetTextSize(double wish)
    {
        _textSize = wish;
        UpdateLayoutMode();
    }

    // ---- where the keyboard was before a question or the search lay over the page ----
    private IInputElement? _focusBefore;
    private object? _pageBefore;

    private void RememberFocus() => (_focusBefore, _pageBefore) = (System.Windows.Input.Keyboard.FocusedElement, Vm?.CurrentPage);

    /// <summary>What had the focus is hidden now, and Windows would leave the keyboard nowhere. On another page the entry of the side bar gets it.</summary>
    private void GiveFocusBack() => Dispatcher.BeginInvoke(() =>
    {
        if (Vm is not { } vm || !IsVisible || System.Windows.Input.Keyboard.FocusedElement is UIElement { IsVisible: true } and not Window) return;
        if (_focusBefore is UIElement { IsVisible: true, IsEnabled: true } before and not Window && ReferenceEquals(_pageBefore, vm.CurrentPage) && before.Focus()) return;
        var list = vm.SelectedAbove is null ? NavBottom : Nav;
        if (list.ItemContainerGenerator.ContainerFromItem(vm.SelectedNav) is UIElement entry) entry.Focus(); else list.Focus();
    }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    /// <summary>
    /// Whether "Overlay" and "Panel" can stand beside their icons, which nobody knows who opens Volt for the first time. The numbers are the
    /// widths of the longer language: both buttons and the one for recording, the time and the marker while it records, the search.
    /// </summary>
    internal static bool WordsFit(double width, bool compact, bool recording) =>
        width - (compact ? 64 : 216) - 32 >= 365 + (recording ? 90 : 0) + (width < 760 ? 44 : 238);

    private void UpdateLayoutMode()
    {
        if (Vm is null || Sidebar is null) return;
        double scale = Services.TextSize.Fit(_textSize, ActualWidth, ActualHeight);
        if (Shell.LayoutTransform is not System.Windows.Media.ScaleTransform now || now.ScaleX != scale)
        {
            var larger = new System.Windows.Media.ScaleTransform(scale, scale);
            larger.Freeze();
            Shell.LayoutTransform = larger;
            Application.Current.Resources["TextSize"] = larger;
            // Letters fitted to whole points of the screen are blurred when they are enlarged.
            System.Windows.Media.TextOptions.SetTextFormattingMode(this, scale > 1 ? System.Windows.Media.TextFormattingMode.Ideal : System.Windows.Media.TextFormattingMode.Display);
        }
        double width = ActualWidth / scale;
        bool narrow = width < 900;
        bool compact = narrow || _collapseNavigation;
        Vm.CompactNav = compact;
        Sidebar.Width = compact ? 64 : 216;
        AppName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MenuToggle.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        CompactLogo.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        OverlayLabel.Visibility = PanelLabel.Visibility = WordsFit(width, compact, Vm.IsRecording) ? Visibility.Visible : Visibility.Collapsed;
        SearchLabel.Visibility = SearchShortcut.Visibility = width < 760 ? Visibility.Collapsed : Visibility.Visible;
        SearchButton.Width = width < 760 ? 38 : 232;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(WndProc);
        if (Vm is { } vm)
        {
            TakeKeys(vm.Services.Settings.MarkerHotkey);
            vm.Settings.HotkeyChanged += TakeKeys;
            vm.KeysChanged += () => TakeKeys(vm.Services.Settings.MarkerHotkey);
        }
        UpdateLayoutMode();
    }

    /// <summary>
    /// A key Volt takes works in no other program, and Volt sits in the tray all day. So each is taken only while it is of use:
    /// Ctrl+Alt+M and Ctrl+Alt+B while recording (the first also while driver delays are measured) and Ctrl+Alt+O while a game runs; editors for programmers use both for other things.
    /// </summary>
    private void TakeKeys(bool on)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => TakeKeys(on)); return; }
        if (_source is null) return;
        var (marker, overlay) = Vm is { } vm ? MainViewModel.UsefulKeys(vm.IsRecording, vm.OverlayVisible, vm.WatchesGames, vm.GameRuns) : (false, false);
        Take(HotkeyId, on && (marker || Vm is { DriverDelay.Running: true }), MOD_CONTROL | MOD_ALT, 0x4D);
        Take(RunHotkeyId, on && marker, MOD_CONTROL | MOD_ALT, 0x42);
        Take(OverlayHotkeyId, on && overlay, MOD_CONTROL | MOD_ALT, 0x4F);
        bool freeze = Take(FreezeHotkeyId, on, MOD_CONTROL | MOD_ALT | MOD_SHIFT, 0x46);
        if (Vm is { } model) model.Freeze.HotkeyFailed = !freeze;
    }

    private bool Take(int id, bool wanted, uint modifiers, uint key)
    {
        if (wanted == _keys.Contains(id)) return wanted;
        if (!wanted) { UnregisterHotKey(_source!.Handle, id); _keys.Remove(id); return false; }
        if (!RegisterHotKey(_source!.Handle, id, modifiers | MOD_NOREPEAT, key)) return false;
        _keys.Add(id);
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            Vm?.AddMarker();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == RunHotkeyId)
        {
            Vm?.ToggleRun();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == OverlayHotkeyId)
        {
            Vm?.ToggleOverlay();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == FreezeHotkeyId)
        {
            _ = Vm?.Freeze.CaptureForegroundAsync();
            handled = true;
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
