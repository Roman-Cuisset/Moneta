using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;

namespace Moneta.App;

public partial class WindowCaption : UserControl
{
    public const double HeightInDip = 36;
    private const double ResizeEdge = 6;
    private const int HitMaximize = 9;
    private bool _maximizeHot;
    private bool _maximizePressed;

    public WindowCaption() => InitializeComponent();

    public bool DialogCaption
    {
        get => CaptionMinimize.Visibility == Visibility.Collapsed;
        set => CaptionMinimize.Visibility = CaptionMaximize.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Attach(Window window)
    {
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = HeightInDip - ResizeEdge,
            ResizeBorderThickness = new Thickness(ResizeEdge),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        // HwndSource gives the most recently added hook priority. Install ours
        // after WindowChrome has registered its own SourceInitialized handler.
        window.SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(window)).AddHook(WindowMessage);
    }

    private nint WindowMessage(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case 0x0083: // WM_NCCALCSIZE
                handled = FitMaximizedClient(handle, lParam);
                break;
            case 0x0084: // WM_NCHITTEST, needed by the Windows 11 Snap Layouts flyout.
                if (IsMaximizeAt(ScreenPoint(lParam)))
                {
                    handled = true;
                    return HitMaximize;
                }
                break;
            case 0x00A0: // WM_NCMOUSEMOVE
                var hot = wParam == HitMaximize;
                if (hot && !_maximizeHot)
                {
                    var tracking = new MouseTracking { Size = Marshal.SizeOf<MouseTracking>(), Flags = 0x12, Window = handle };
                    _ = TrackMouseEvent(ref tracking); // TME_NONCLIENT | TME_LEAVE
                }
                SetMaximizeState(hot, _maximizePressed);
                break;
            case 0x00A2 when wParam == HitMaximize && !_maximizePressed: // WM_NCLBUTTONUP without a captured press
                handled = true;
                break;
            case 0x00A1 when wParam == HitMaximize: // WM_NCLBUTTONDOWN
            case 0x00A3 when wParam == HitMaximize: // WM_NCLBUTTONDBLCLK
                _ = SetCapture(handle);
                SetMaximizeState(true, GetCapture() == handle);
                handled = true;
                break;
            case 0x0200 when _maximizePressed: // WM_MOUSEMOVE during native capture
                SetMaximizeState(IsMaximizeAt(ClientPoint(handle, lParam)), true);
                handled = true;
                break;
            case 0x0202 when _maximizePressed: // WM_LBUTTONUP
                var click = IsMaximizeAt(ClientPoint(handle, lParam));
                SetMaximizeState(click, false);
                if (GetCapture() == handle) _ = ReleaseCapture();
                if (click && Window.GetWindow(this) is { } owner) ToggleMaximize(owner);
                handled = true;
                break;
            case 0x02A2: // WM_NCMOUSELEAVE
                SetMaximizeState(false, _maximizePressed);
                break;
            case 0x0215: // WM_CAPTURECHANGED
            case 0x001F: // WM_CANCELMODE
            case 0x0086 when wParam == nint.Zero: // WM_NCACTIVATE (deactivated)
                SetMaximizeState(false, false);
                break;
        }
        return nint.Zero;
    }

    private bool IsMaximizeAt(Point screen)
    {
        if (!CaptionMaximize.IsVisible || !CaptionMaximize.IsEnabled)
            return false;
        return new Rect(CaptionMaximize.RenderSize).Contains(CaptionMaximize.PointFromScreen(screen));
    }

    private void SetMaximizeState(bool hot, bool pressed)
    {
        if (_maximizeHot == hot && _maximizePressed == pressed) return;
        _maximizeHot = hot;
        _maximizePressed = pressed;
        CaptionMaximize.Tag = hot ? pressed ? "Pressed" : "Hover" : null;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner) SystemCommands.MinimizeWindow(owner);
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner) ToggleMaximize(owner);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner) SystemCommands.CloseWindow(owner);
    }

    private void SystemMenu_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner)
            SystemCommands.ShowSystemMenu(owner, CaptionSystemMenu.PointToScreen(new Point(0, CaptionSystemMenu.ActualHeight)));
    }

    private static void ToggleMaximize(Window owner)
    {
        if (owner.WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(owner);
        else
            SystemCommands.MaximizeWindow(owner);
    }

    private static bool FitMaximizedClient(nint handle, nint parameters)
    {
        if (parameters == nint.Zero || !IsZoomed(handle) ||
            !WindowWorkArea.TryGetMonitorAreas(WindowWorkArea.FindMonitor(handle), out _, out var work))
            return false;
        // The first RECT is the proposed client area in both forms of WM_NCCALCSIZE.
        // Keep the shell's invisible resize overhang outside the WPF client.
        var proposed = Marshal.PtrToStructure<NativeRect>(parameters);
        proposed.Left = Math.Max(proposed.Left, (int)work.Left);
        proposed.Top = Math.Max(proposed.Top, (int)work.Top);
        proposed.Right = Math.Min(proposed.Right, (int)work.Right);
        proposed.Bottom = Math.Min(proposed.Bottom, (int)work.Bottom);
        if (proposed.Left >= proposed.Right || proposed.Top >= proposed.Bottom)
            return false;
        Marshal.StructureToPtr(proposed, parameters, false);
        return true;
    }

    private static Point ScreenPoint(nint parameter) => new(unchecked((short)(long)parameter), unchecked((short)((long)parameter >> 16)));

    private static Point ClientPoint(nint handle, nint parameter)
    {
        var client = ScreenPoint(parameter);
        var native = new NativePoint { X = (int)client.X, Y = (int)client.Y };
        return ClientToScreen(handle, ref native) ? new Point(native.X, native.Y) : new Point(double.NaN, double.NaN);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking
    {
        public int Size;
        public uint Flags;
        public nint Window;
        public uint HoverTime;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref MouseTracking tracking);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetCapture(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetCapture();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint handle, ref NativePoint point);
}
