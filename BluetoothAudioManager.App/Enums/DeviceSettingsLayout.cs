namespace BluetoothAudioManager.App.Enums;

/// <summary>Where each device's settings show.</summary>
public enum DeviceSettingsLayout
{
    /// <summary>In place of the pictures and volume, opened with the device's settings button.</summary>
    BehindButton,

    /// <summary>Always, under the volume, for Always show device settings.</summary>
    Below,

    /// <summary>Always, to the right of smaller pictures, for Compact mode.</summary>
    Beside,
}
