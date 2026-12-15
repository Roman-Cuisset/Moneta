using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Moneta.Core.Presentation;

namespace Moneta.App;

/// <summary>
/// Keeps a window inside the work area of its current monitor. The window is
/// corrected before it is shown when possible, and only when its current
/// physical rectangle is not valid.
/// </summary>
public sealed class WindowWorkArea
{
    private static readonly ConditionalWeakTable<Window, WindowWorkArea> Instances = new();
    public static readonly DependencyProperty FitDialogProperty = DependencyProperty.RegisterAttached(
        "FitDialog", typeof(bool), typeof(WindowWorkArea), new PropertyMetadata(false, OnFitDialogChanged));
    public static readonly DependencyProperty RegularMarginProperty = DependencyProperty.RegisterAttached(
        "RegularMargin", typeof(Thickness), typeof(WindowWorkArea), new PropertyMetadata(new Thickness(16)));
    private static readonly DependencyPropertyKey IsCompactPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsCompact", typeof(bool), typeof(WindowWorkArea), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty IsCompactProperty = IsCompactPropertyKey.DependencyProperty;

    private readonly Window _window;
    private (double MinWidth, double MinHeight, double MaxWidth, double MaxHeight)? _limits;
    private nint _monitor;
    private bool _applying;

    private WindowWorkArea(Window window)
    {
        _window = window;
        window.SourceInitialized += OnSourceInitialized;
        window.Loaded += OnLoaded;
        window.SizeChanged += OnSizeChanged;
        window.DpiChanged += OnDpiChanged;
        window.LocationChanged += OnLocationChanged;
        window.StateChanged += OnStateChanged;
        window.Closed += OnClosed;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    public static bool GetFitDialog(DependencyObject target) => (bool)target.GetValue(FitDialogProperty);
    public static void SetFitDialog(DependencyObject target, bool value) => target.SetValue(FitDialogProperty, value);
    public static Thickness GetRegularMargin(DependencyObject target) => (Thickness)target.GetValue(RegularMarginProperty);
    public static void SetRegularMargin(DependencyObject target, Thickness value) => target.SetValue(RegularMarginProperty, value);
    public static bool GetIsCompact(DependencyObject target) => (bool)target.GetValue(IsCompactProperty);

    private static void OnFitDialogChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Window window && e.NewValue is true) Attach(window);
    }

    internal static void Attach(Window window) =>
        Instances.GetValue(window, static view => new WindowWorkArea(view)).Apply(force: true);

    private void OnSourceInitialized(object? sender, EventArgs e) => Apply(force: true);

    private void OnLoaded(object sender, RoutedEventArgs e) => Apply(force: true);

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        _window.SetValue(IsCompactPropertyKey, e.NewSize.Height < 510);

    private void OnDpiChanged(object sender, DpiChangedEventArgs e) => Apply(force: true);

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        if (!_applying) Apply(force: false);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (!_applying && _window.WindowState != WindowState.Minimized) Apply(force: true);
    }

    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.WorkArea) or null or "")
            Apply(force: true);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _window.SourceInitialized -= OnSourceInitialized;
        _window.Loaded -= OnLoaded;
        _window.SizeChanged -= OnSizeChanged;
        _window.DpiChanged -= OnDpiChanged;
        _window.LocationChanged -= OnLocationChanged;
        _window.StateChanged -= OnStateChanged;
        _window.Closed -= OnClosed;
        Instances.Remove(_window);
    }

    private void Apply(bool force)
    {
        if (_applying) return;
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == nint.Zero) return;

        var monitor = FindMonitor(handle);
        if (monitor == nint.Zero || (!force && monitor == _monitor)) return;
        if (!TryGetMonitorAreas(monitor, out _, out var work)) return;

        _applying = true;
        try
        {
            _monitor = monitor;
            var dpi = VisualTreeHelper.GetDpi(_window);
            var limits = _limits ??= (_window.MinWidth, _window.MinHeight, _window.MaxWidth, _window.MaxHeight);
            _window.SetCurrentValue(FrameworkElement.MinWidthProperty,
                Math.Min(limits.MinWidth, work.Width / dpi.DpiScaleX));
            _window.SetCurrentValue(FrameworkElement.MinHeightProperty,
                Math.Min(limits.MinHeight, work.Height / dpi.DpiScaleY));
            // WindowChrome makes the invisible resize frame part of the client.
            // A work-area MaxWidth/MaxHeight would clip rendering at the right
            // and bottom by exactly that frame. Lay out the whole HWND and
            // constrain only the content to the usable monitor rectangle.
            if (_window is MainWindow main)
            {
                var inset = new Thickness();
                if (_window.WindowState == WindowState.Maximized && GetWindowRect(handle, out var rect))
                    inset = new Thickness(Math.Max(0, work.Left - rect.Left) / dpi.DpiScaleX,
                        Math.Max(0, work.Top - rect.Top) / dpi.DpiScaleY,
                        Math.Max(0, rect.Right - work.Right) / dpi.DpiScaleX,
                        Math.Max(0, rect.Bottom - work.Bottom) / dpi.DpiScaleY);
                main.ClientLayout.Margin = inset;
            }
            else
            {
                _window.SetCurrentValue(FrameworkElement.MaxWidthProperty,
                    Math.Min(limits.MaxWidth, work.Width / dpi.DpiScaleX));
                _window.SetCurrentValue(FrameworkElement.MaxHeightProperty,
                    Math.Min(limits.MaxHeight, work.Height / dpi.DpiScaleY));
            }

            if (_window.WindowState is WindowState.Minimized or WindowState.Maximized) return;

            if (!GetWindowRect(handle, out var current)) return;
            var desired = new PixelRect(
                current.Left,
                current.Top,
                current.Right - current.Left,
                current.Bottom - current.Top);
            var fitted = WindowPlacement.Fit(desired, work, limits.MinWidth, limits.MinHeight,
                dpi.DpiScaleX, dpi.DpiScaleY);
            if (fitted == desired) return;

            const uint noZOrder = 0x0004;
            const uint noActivate = 0x0010;
            _ = SetWindowPos(handle, nint.Zero,
                (int)Math.Round(fitted.Left), (int)Math.Round(fitted.Top),
                (int)Math.Round(fitted.Width), (int)Math.Round(fitted.Height),
                noZOrder | noActivate);
        }
        finally
        {
            _applying = false;
        }
    }

    internal static nint FindMonitor(nint handle) => MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST

    internal static bool TryGetMonitorAreas(nint monitor, out PixelRect bounds, out PixelRect work)
    {
        bounds = default;
        work = default;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfoW(monitor, ref info)) return false;
        bounds = ToPixels(info.Monitor);
        work = ToPixels(info.Work);
        return bounds.IsUsable && work.IsUsable;
    }

    private static PixelRect ToPixels(NativeRect rect) =>
        new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint handle, int flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint handle, out NativeRect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint handle, nint insertAfter, int x, int y, int width, int height, uint flags);
}
