using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace BluetoothAudioManager.Core.Services;

/// <summary>
/// Reports when a Bluetooth device is paired, unpaired or changed, such as renamed, so the list of devices only has to be
/// read again when something happened. Events are raised on a background thread, and one change can raise several.
/// </summary>
public sealed class PairedDeviceWatcher : IDisposable
{
    private readonly DeviceWatcher _watcher;

    // The watcher first reports every device already paired, which the list read at startup has.
    private volatile bool _enumerated;

    /// <summary>Starts watching straight away.</summary>
    public PairedDeviceWatcher()
    {
        _watcher = DeviceInformation.CreateWatcher(
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [],
            DeviceInformationKind.AssociationEndpoint);

        // Windows only reports changes once Added and Updated both have a handler.
        _watcher.Added += (_, _) => OnChanged();
        _watcher.Updated += (_, _) => OnChanged();
        _watcher.Removed += (_, _) => OnChanged();
        _watcher.EnumerationCompleted += (_, _) => _enumerated = true;
        _watcher.Start();
    }

    /// <summary>Raised when the paired devices may have changed.</summary>
    public event Action? Changed;

    private void OnChanged()
    {
        if (_enumerated)
            Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            _watcher.Stop();
    }
}
