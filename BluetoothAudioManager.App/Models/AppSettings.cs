using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BluetoothAudioManager.App.Enums;
using BluetoothAudioManager.App.Services;
using BluetoothAudioManager.Core.Models;

namespace BluetoothAudioManager.App.Models;

/// <summary>
/// The user's preferences, saved in their app data folder. Device readings aren't saved here, apart from the Jabra
/// sound settings last read, so they can be shown while the headset is off.
/// </summary>
public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BluetoothAudioManager",
        "settings.json");

    /// <summary>The height the user dragged the window to, or null if they haven't.</summary>
    public double? WindowHeight { get; set; }

    /// <summary>Whether the window opens where it was last dragged to, rather than in the bottom-right corner. Off by default.</summary>
    public bool RememberPosition { get; set; }

    /// <summary>The left edge of where the window was last dragged to, or null if it hasn't been.</summary>
    public double? WindowLeft { get; set; }

    /// <summary>The top edge of where the window was last dragged to, or null if it hasn't been.</summary>
    public double? WindowTop { get; set; }

    public bool EarDetectionEnabled { get; set; }

    public bool LowBatteryEnabled { get; set; }

    public int LowBatteryLevel { get; set; } = 20;

    /// <summary>
    /// The order the user dragged the devices into: "AirPods" for the AirPods row, and the Windows name for others.
    /// Devices that aren't paired right now stay in it, so they return to their place.
    /// </summary>
    public List<string> DeviceOrder { get; set; } = [];

    /// <summary>
    /// The devices the user chose not to show in the app, by the same keys as <see cref="DeviceOrder"/>. They stay paired
    /// in Windows. A hidden device that isn't paired right now stays hidden, for when it's paired again.
    /// </summary>
    public List<string> HiddenDevices { get; set; } = [];

    /// <summary>
    /// Each device's volume, by the same keys as <see cref="DeviceOrder"/>, so its slider still shows and changes it while
    /// the device is disconnected.
    /// </summary>
    public Dictionary<string, SavedVolume> DeviceVolumes { get; set; } = [];

    /// <summary>Low battery settings for other headphones, by their Windows name.</summary>
    public Dictionary<string, DeviceLowBattery> DeviceLowBattery { get; set; } = [];

    /// <summary>
    /// Whether music stops during HearThrough, for Jabra headsets by their Windows name. Used for a headset that can't say
    /// itself, as it only shows by the HearThrough mode it's in.
    /// </summary>
    public Dictionary<string, bool> JabraPauseOnHearThrough { get; set; } = [];

    /// <summary>
    /// The sound settings last read from each Jabra headset, by its Windows name, shown dimmed while it's off.
    /// A headset never read has none, so its settings stay hidden, as it isn't known which ones it has.
    /// </summary>
    public Dictionary<string, JabraSoundSettings> JabraLastSoundSettings { get; set; } = [];

    /// <summary>How see-through the window is, in percent: 0 is solid, and 100 is the most allowed, so it's never fully see-through.</summary>
    public int Transparency { get; set; } = WindowBackdrop.DefaultTransparency;

    /// <summary>Whether the app uses its light theme. Dark is the default.</summary>
    public bool UseLightTheme { get; set; }

    /// <summary>Whether the Bluetooth symbol in the tray icon and the title bar turns blue while any headphones are connected. Off by default.</summary>
    public bool BlueIconWhenConnected { get; set; }

    /// <summary>Whether every device shows its settings under it all the time, with no settings button, so they take no clicks.</summary>
    public bool AlwaysShowDeviceSettings { get; set; }

    /// <summary>Whether devices show smaller pictures with their settings beside them, and AirPods without their case's picture. Off by default.</summary>
    public bool CompactMode { get; set; }

    /// <summary>Where each device's settings show. Compact mode wins, as it always shows them too.</summary>
    [JsonIgnore]
    public DeviceSettingsLayout SettingsLayout =>
        CompactMode ? DeviceSettingsLayout.Beside
        : AlwaysShowDeviceSettings ? DeviceSettingsLayout.Below
        : DeviceSettingsLayout.BehindButton;

    /// <summary>
    /// The partner key Jabra gives registered developers, which its kit needs to read Jabra headsets' battery levels.
    /// It's added to the settings file by hand, so it never ends up in the code.
    /// </summary>
    public string? JabraPartnerKey { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception)
        {
            // Missing or unreadable settings just mean the defaults.
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception)
        {
            // The toggle still works for this run if the file can't be written.
        }
    }
}
