using BluetoothAudioManager.Core.Enums;

namespace BluetoothAudioManager.Core.Interfaces;

/// <summary>Follows an audio device's connection, and makes it the system output. Events are raised on a background thread.</summary>
public interface IAudioDeviceConnection : IDisposable
{
    event Action<DeviceConnectionState>? StateChanged;

    DeviceConnectionState State { get; }

    /// <summary>
    /// Whether the app can connect and disconnect the device. For a headset on its own USB adapter,
    /// this depends on Jabra's kit supporting the adapter, and can change once the kit has found it.
    /// </summary>
    bool CanConnect { get; }

    /// <summary>Whether a Windows name, of a device or a sound output, belongs to this device.</summary>
    bool Matches(string name);

    /// <summary>Checks for the device again, so one added or removed while the app runs is noticed.</summary>
    Task FindDevicesAsync();

    Task<DeviceActionResult> ConnectAsync(TimeSpan timeout);

    Task<DeviceActionResult> DisconnectAsync(TimeSpan timeout);

    Task<DeviceActionResult> ReconnectAsync(TimeSpan timeout);

    /// <summary>Whether Windows has the device's sound output ready, so it can be made the system output.</summary>
    Task<bool> HasOutputAsync();

    Task<bool> IsDefaultOutputAsync();

    /// <returns>Whether Windows accepted the change.</returns>
    Task<bool> SetAsDefaultOutputAsync();
}
