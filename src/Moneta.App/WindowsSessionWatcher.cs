using Microsoft.Win32;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

/// <summary>
/// Adapts Windows session switch and power events to <see cref="ProtectedSession"/> lock reasons.
/// Resuming from sleep always keeps the protected session locked until explicit re-authentication.
/// </summary>
public sealed class WindowsSessionWatcher : IDisposable
{
    private readonly Action<LockReason> _onLock;
    private bool _disposed;

    public WindowsSessionWatcher(Action<LockReason> onLock)
    {
        ArgumentNullException.ThrowIfNull(onLock);
        _onLock = onLock;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            _onLock(LockReason.SessionLocked);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            _onLock(LockReason.Suspending);
        else if (e.Mode == PowerModes.Resume)
            _onLock(LockReason.Resuming);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }
}
