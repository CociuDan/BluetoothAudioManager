using Jabra.NET.Sdk.Core;
using Jabra.NET.Sdk.Core.Types;
using Jabra.NET.Sdk.DevicePairing;
using Jabra.NET.Sdk.Properties;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Helpers;
using BluetoothAudioManager.Core.Models;
using BluetoothAudioManager.Shared.Extensions;

namespace BluetoothAudioManager.Core.Services;

/// <summary>
/// Reads Jabra headsets' names and battery levels, connects them through their adapter, and reads and changes their sound
/// settings, using Jabra's own kit.
/// The kit needs a partner key from Jabra. Changed is raised on a background thread.
/// </summary>
public sealed class JabraHeadsets : IDisposable
{
    private const string BatteryProperty = "batteryLevel";
    private const string ChargingProperty = "isCharging";
    private const string SoundModeProperty = "ancMode";
    private const string HearThroughLevelProperty = "hearThroughLevel";
    private const string SidetoneProperty = "sidetoneEnabled";
    private const string MixProperty = "hearThroughMixEnabled";

    // Some headsets never answer for a setting they don't have, so reading one gives up after this long.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly HashSet<IDevice> _devices = [];
    private readonly Dictionary<IDevice, JabraHeadsetStatus> _headsets = [];
    private readonly Dictionary<string, IBluetoothDongle> _adapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastHeadsetNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int?> _lastLevels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IDisposable> _subscriptions = [];
    private BluetoothModule? _bluetooth;
    private IPropertyFactory? _properties;

    public event Action? Changed;

    /// <summary>The names of the Jabra devices the kit sees now, adapters included, for the log.</summary>
    public IReadOnlyList<string> DeviceNames
    {
        get
        {
            lock (_lock)
            {
                return _devices.Select(device => device.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
    }

    public async Task StartAsync(string partnerKey)
    {
        var sdk = Init.InitManualSdk(new Config(
            partnerKey: partnerKey,
            appId: "BluetoothAudioManager",
            appName: "Bluetooth Audio Manager"));
        var properties = await new PropertyModule(sdk).CreatePropertyFactory();
        _properties = properties;
        _bluetooth = new BluetoothModule(sdk);

        // Listening starts before the kit looks for devices, so none are missed.
        lock (_lock)
        {
            _subscriptions.Add(sdk.DeviceAdded.Subscribe(device => OnDeviceAddedAsync(device, properties).Forget()));
            _subscriptions.Add(sdk.DeviceRemoved.Subscribe(OnDeviceRemoved));
        }

        await sdk.Start();
        Changed?.Invoke();
    }

    /// <summary>The headset connected through the named adapter, or the only headset found if the kit doesn't say which adapter it uses.</summary>
    /// <remarks>
    /// A headset charging from a USB cable also appears a second time, connected by USB, and can be removed and added again.
    /// So a missing level is taken from that second copy, or else is the last level the headset reported.
    /// </remarks>
    public JabraHeadsetStatus? FindByAdapter(string adapterName)
    {
        lock (_lock)
        {
            var headsets = _headsets.Values.ToList();
            var headset = headsets.FirstOrDefault(headset => string.Equals(headset.AdapterName, adapterName, StringComparison.OrdinalIgnoreCase))
                ?? (headsets.Count == 1 ? headsets[0] : null);
            if (headset is null)
                return null;

            var copies = headsets.Where(other => string.Equals(other.Name, headset.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            var level = headset.BatteryPercent
                ?? copies.Select(other => other.BatteryPercent).FirstOrDefault(percent => percent is not null)
                ?? _lastLevels.GetValueOrDefault(headset.Name);
            return headset with { BatteryPercent = level, IsCharging = copies.Any(other => other.IsCharging) };
        }
    }

    /// <summary>
    /// The headset with this name connected straight to the PC over Bluetooth, such as an Evolve2 75 paired with Windows
    /// instead of its Link adapter, or null if the kit doesn't see it or sees it through an adapter, whose row shows it.
    /// </summary>
    public JabraHeadsetStatus? FindDirect(string headsetName)
    {
        lock (_lock)
        {
            var copies = _headsets.Values
                .Where(headset => string.Equals(headset.Name, headsetName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (copies.Count == 0 || copies.Any(headset => headset.AdapterName is not null))
                return null;

            // Charging from a USB cable can list it twice, as with an adapter, so the level comes from either copy.
            var level = copies.Select(headset => headset.BatteryPercent).FirstOrDefault(percent => percent is not null)
                ?? _lastLevels.GetValueOrDefault(headsetName);
            return copies[0] with { BatteryPercent = level, IsCharging = copies.Any(headset => headset.IsCharging) };
        }
    }

    /// <summary>The connected headset's name, or the last one seen on this adapter, so the name stays while the headset is off.</summary>
    public string? HeadsetNameFor(string adapterName)
    {
        if (FindByAdapter(adapterName)?.Name is { } name)
            return name;

        lock (_lock)
        {
            return _lastHeadsetNames.GetValueOrDefault(adapterName);
        }
    }

    /// <summary>
    /// Whether the kit sees this adapter, and so can be trusted to say whether its headset is connected. The kit having
    /// started, or seeing some other Jabra device, says nothing about this one.
    /// </summary>
    public bool SeesAdapter(string adapterName)
    {
        lock (_lock)
        {
            return _devices.Any(device => string.Equals(device.Name, adapterName, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Whether the adapter has a headset connected: one the kit lists, or else one in the adapter's own list. The kit
    /// doesn't list every headset connected through an adapter, as some can say little about themselves over Bluetooth.
    /// </summary>
    public async Task<bool> HasHeadsetAsync(string adapterName)
    {
        if (FindByAdapter(adapterName) is not null)
            return true;

        if (AdapterFor(adapterName) is not { } adapter)
            return false;

        try
        {
            var paired = await adapter.GetPairingList().WaitAsync(ReadTimeout);
            return paired.Any(entry => entry.ConnectionStatus == BluetoothConnectionStatus.CONNECTED);
        }
        catch (Exception)
        {
            // An adapter that doesn't answer is asked again at the next check, a few seconds later.
            return false;
        }
    }

    /// <summary>Whether the kit can connect and disconnect headsets through this adapter.</summary>
    public bool CanConnect(string adapterName)
    {
        lock (_lock)
        {
            return _adapters.ContainsKey(adapterName);
        }
    }

    /// <summary>Asks the adapter to connect the headset paired with it, preferring the one last seen on it.</summary>
    /// <returns>Whether the adapter was asked, which doesn't mean the headset has connected yet.</returns>
    public async Task<bool> ConnectAsync(string adapterName, TimeSpan timeout)
    {
        if (AdapterFor(adapterName) is not { } adapter)
            return false;

        var paired = await adapter.GetPairingList();
        if (paired.Any(entry => entry.ConnectionStatus == BluetoothConnectionStatus.CONNECTED))
            return true;

        var lastName = HeadsetNameFor(adapterName);
        var headset = paired.FirstOrDefault(entry => string.Equals(entry.BluetoothName, lastName, StringComparison.OrdinalIgnoreCase))
            ?? paired.FirstOrDefault();
        if (headset is null)
            return false;

        await adapter.ConnectTo(headset, timeout);
        return true;
    }

    /// <summary>Asks the adapter to disconnect every headset connected to it.</summary>
    /// <returns>Whether the adapter was asked.</returns>
    public async Task<bool> DisconnectAsync(string adapterName)
    {
        if (AdapterFor(adapterName) is not { } adapter)
            return false;

        foreach (var entry in await adapter.GetPairingList())
        {
            if (entry.ConnectionStatus == BluetoothConnectionStatus.CONNECTED)
                await adapter.DisconnectFrom(entry);
        }

        return true;
    }

    /// <summary>
    /// Reads the sound mode, HearThrough level and sidetone of the headset with this name, connected through an adapter
    /// or straight to the PC.
    /// </summary>
    /// <returns>The settings, each null if the headset doesn't have it, or null if the kit doesn't see the headset.</returns>
    public async Task<JabraSoundSettings?> ReadSoundSettingsAsync(string headsetName)
    {
        if (_properties is not { } properties || DeviceNamed(headsetName) is not { } device)
            return null;

        var mode = await ReadAsync(properties, device, SoundModeProperty);
        var level = await ReadAsync(properties, device, HearThroughLevelProperty);
        var sidetone = await ReadAsync(properties, device, SidetoneProperty);
        var mix = await ReadAsync(properties, device, MixProperty);
        var modeName = (mode as StringPropertyValue)?.Value;

        // A headset with its own mix setting says whether music stops; otherwise only its HearThrough mode shows it.
        return new JabraSoundSettings(
            JabraSoundModes.FromKit(modeName),
            level is IntegerPropertyValue { Value: var number } ? number : null,
            sidetone is BooleanPropertyValue { Value: var on } ? on : null,
            mix is BooleanPropertyValue { Value: var mixes } ? !mixes : JabraSoundModes.PausesMusic(modeName));
    }

    /// <summary>Sets the headset's sound mode.</summary>
    /// <param name="pauseOnHearThrough">For HearThrough, whether music stops rather than mixing with the sound around you.</param>
    /// <returns>Whether the headset took it.</returns>
    public Task<bool> SetSoundModeAsync(string headsetName, JabraSoundMode mode, bool pauseOnHearThrough) =>
        WriteAsync(headsetName, SoundModeProperty, JabraSoundModes.ToKit(mode, pauseOnHearThrough));

    /// <summary>
    /// Sets whether music stops during HearThrough, through the headset's own mix setting if it has one, and by switching
    /// between its two HearThrough modes while HearThrough is on.
    /// </summary>
    /// <returns>Whether the headset took it either way.</returns>
    public async Task<bool> SetPauseOnHearThroughAsync(string headsetName, bool pause, bool inHearThrough)
    {
        var mixSet = await WriteAsync(headsetName, MixProperty, !pause);
        var modeSet = inHearThrough && await SetSoundModeAsync(headsetName, JabraSoundMode.HearThrough, pause);
        return mixSet || modeSet || !inHearThrough;
    }

    /// <summary>Sets how much of the sound around you HearThrough lets in.</summary>
    /// <returns>Whether the headset took it.</returns>
    public Task<bool> SetHearThroughLevelAsync(string headsetName, int level) =>
        WriteAsync(headsetName, HearThroughLevelProperty, Math.Clamp(level, JabraSoundSettings.LowestHearThroughLevel, JabraSoundSettings.HighestHearThroughLevel));

    /// <summary>Turns sidetone, which lets you hear your own voice while you talk, on or off.</summary>
    /// <returns>Whether the headset took it.</returns>
    public Task<bool> SetSidetoneAsync(string headsetName, bool on) =>
        WriteAsync(headsetName, SidetoneProperty, on);

    private IBluetoothDongle? AdapterFor(string adapterName)
    {
        lock (_lock)
        {
            return _adapters.GetValueOrDefault(adapterName);
        }
    }

    // A headset charging from a USB cable is listed twice, and either copy can be asked for its settings.
    private IDevice? DeviceNamed(string headsetName)
    {
        lock (_lock)
        {
            return _headsets.Keys.FirstOrDefault(device => string.Equals(device.Name, headsetName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private async Task<bool> WriteAsync(string headsetName, string propertyName, PropertyValue value)
    {
        if (_properties is not { } properties || DeviceNamed(headsetName) is not { } device)
            return false;

        try
        {
            var map = await properties.CreateProperties(device, [propertyName]);
            await map.StartTransaction().Set(propertyName, value).Commit();
            return true;
        }
        catch (Exception)
        {
            // The headset refused the value or went away, and the settings show what it has once read again.
            return false;
        }
    }

    private static async Task<PropertyValue?> ReadAsync(IPropertyFactory properties, IDevice device, string propertyName)
    {
        try
        {
            var property = (await properties.CreateProperties(device, [propertyName]))[propertyName];
            if (!property.IsReadWrite)
                return null;

            return await property.Get().WaitAsync(ReadTimeout);
        }
        catch (Exception)
        {
            // A setting the headset doesn't have fails or doesn't answer, and isn't shown.
            return null;
        }
    }

    private async Task OnDeviceAddedAsync(IDevice device, IPropertyFactory properties)
    {
        lock (_lock)
        {
            _devices.Add(device);
        }

        // Seeing an adapter is what makes the kit trusted for it, so the rows check their connection again.
        Changed?.Invoke();

        // Adapters the kit can control are kept for connecting, and aren't headsets themselves.
        try
        {
            if (_bluetooth is not null && await _bluetooth.CreateBluetoothDongle(device) is { } adapter)
            {
                lock (_lock)
                {
                    _adapters[device.Name] = adapter;
                }

                Changed?.Invoke();
                return;
            }
        }
        catch (Exception)
        {
            // Treated as a device that isn't a controllable adapter.
        }

        try
        {
            var subscription = device.ConnectionList.Subscribe(connections => SetAdapter(device, connections));
            lock (_lock)
            {
                _subscriptions.Add(subscription);
            }

            var battery = (await properties.CreateProperties(device, [BatteryProperty]))[BatteryProperty];

            // Watched before the first read, and kept if that read fails, as it can while the headset charges.
            var watch = battery.Watch.Subscribe(value => SetBattery(device, ToPercent(value)), _ => { });
            lock (_lock)
            {
                _subscriptions.Add(watch);
            }

            SetBattery(device, ToPercent(await battery.Get()));
        }
        catch (Exception)
        {
            // The adapter itself, and headsets that don't report a level, end up here and show no battery.
        }

        try
        {
            var charging = (await properties.CreateProperties(device, [ChargingProperty]))[ChargingProperty];
            var watch = charging.Watch.Subscribe(value => SetCharging(device, value is BooleanPropertyValue { Value: true }), _ => { });
            lock (_lock)
            {
                _subscriptions.Add(watch);
            }

            SetCharging(device, await charging.Get() is BooleanPropertyValue { Value: true });
        }
        catch (Exception)
        {
            // Headsets that don't say whether they're charging show no charging icon.
        }
    }

    private void SetCharging(IDevice device, bool isCharging)
    {
        lock (_lock)
        {
            // Only headsets already listed for their level or adapter are updated.
            if (_headsets.GetValueOrDefault(device) is not { } current || current.IsCharging == isCharging)
                return;

            _headsets[device] = current with { IsCharging = isCharging };
        }

        Changed?.Invoke();
    }

    private void OnDeviceRemoved(IDevice device)
    {
        lock (_lock)
        {
            _devices.Remove(device);
            _headsets.Remove(device);
            _adapters.Remove(device.Name);
        }

        Changed?.Invoke();
    }

    private void SetAdapter(IDevice device, List<IConnection> connections)
    {
        // A headset on a USB adapter has an indirect connection, whose parent is the adapter.
        var adapter = connections
            .FirstOrDefault(connection => connection.Type == ConnectionType.Indirect && connection.ParentConnection is not null)
            ?.ParentConnection?.Device.Name;

        lock (_lock)
        {
            // The adapter is a Jabra device too, connected directly, and isn't a headset to list.
            var current = _headsets.GetValueOrDefault(device);
            if (adapter is null && current is null)
                return;

            _headsets[device] = new JabraHeadsetStatus(device.Name, adapter, current?.BatteryPercent, current?.IsCharging == true);
            if (adapter is not null)
                _lastHeadsetNames[adapter] = device.Name;
        }

        Changed?.Invoke();
    }

    private void SetBattery(IDevice device, int? percent)
    {
        // Only devices that report a level are listed, which leaves out the adapter.
        // A reading without a level, which a charging headset can send, keeps the level it had.
        if (percent is null)
            return;

        lock (_lock)
        {
            var current = _headsets.GetValueOrDefault(device);
            _headsets[device] = new JabraHeadsetStatus(device.Name, current?.AdapterName, percent, current?.IsCharging == true);
            _lastLevels[device.Name] = percent;
        }

        Changed?.Invoke();
    }

    private static int? ToPercent(PropertyValue value) =>
        value is IntegerPropertyValue { Value: >= 0 and <= 100 } level ? level.Value : null;

    public void Dispose()
    {
        lock (_lock)
        {
            _subscriptions.ForEach(subscription => subscription.Dispose());
            _subscriptions.Clear();
        }
    }
}
