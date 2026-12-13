using System.Text;
using System.Text.Json;
using Jabra.NET.Sdk.Core;
using Jabra.NET.Sdk.Core.Types;
using Jabra.NET.Sdk.Properties;

// Asks each connected Jabra device for every setting Jabra's kit knows, and writes what it found to a text file on
// the desktop, one per device. It only reads values: nothing on the headset is changed.

var lookFor = TimeSpan.FromSeconds(15);
var readTimeout = TimeSpan.FromSeconds(5);

if (ReadPartnerKey() is not { } partnerKey)
{
    Console.WriteLine("No JabraPartnerKey in %AppData%\\BluetoothAudioManager\\settings.json, so Jabra's kit can't start.");
    return 1;
}

var sdk = Init.InitManualSdk(new Config(
    partnerKey: partnerKey,
    appId: "BluetoothAudioManager",
    appName: "Bluetooth Audio Manager"));
var factory = await new PropertyModule(sdk).CreatePropertyFactory();

var devices = new List<IDevice>();
using var added = sdk.DeviceAdded.Subscribe(device =>
{
    lock (devices)
    {
        devices.Add(device);
    }

    Console.WriteLine($"Found {device.Name}.");
});

await sdk.Start();
Console.WriteLine($"Looking for Jabra devices for {lookFor.TotalSeconds:0} seconds. Keep the headset on and connected.");
await Task.Delay(lookFor);

List<IDevice> found;
lock (devices)
{
    found = [.. devices];
}

if (found.Count == 0)
{
    Console.WriteLine("No Jabra devices found. Check the headset is on and its Link adapter is plugged in.");
    return 1;
}

var names = factory.PropertyNames.Order(StringComparer.OrdinalIgnoreCase).ToList();
var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

foreach (var device in found)
{
    Console.WriteLine($"Checking {names.Count} settings on {device.Name}…");

    var changeable = new List<string>();
    var readOnly = new List<string>();
    var unsupported = new List<string>();
    var notReadable = new List<string>();

    foreach (var name in names)
    {
        IProperty property;
        try
        {
            property = (await factory.CreateProperties(device, [name]))[name];
        }
        catch (Exception exception)
        {
            unsupported.Add($"{name}  ({Short(exception)})");
            continue;
        }

        // Commands and write-only settings can't be checked without changing something, so they're only listed.
        if (property.IsExecutable || property.IsWriteOnly || !(property.IsReadOnly || property.IsReadWrite))
        {
            notReadable.Add($"{name}  ({Kind(property)})");
            continue;
        }

        var read = Task.Run(async () => await property.Get());
        if (await Task.WhenAny(read, Task.Delay(readTimeout)) != read)
        {
            unsupported.Add($"{name}  (no answer within {readTimeout.TotalSeconds:0} seconds)");
            continue;
        }

        try
        {
            var line = $"{name} = {Show(await read)}";
            (property.IsReadWrite ? changeable : readOnly).Add(line);
        }
        catch (Exception exception)
        {
            unsupported.Add($"{name}  ({Short(exception)})");
        }
    }

    var report = new StringBuilder()
        .AppendLine($"Jabra settings check for {device.Name}, {DateTime.Now:yyyy-MM-dd HH:mm}")
        .AppendLine("Only values were read. Nothing on the device was changed.")
        .AppendLine()
        .AppendLine($"Can be changed, with the current value ({changeable.Count}):")
        .AppendJoin(Environment.NewLine, changeable.Select(line => "  " + line)).AppendLine()
        .AppendLine()
        .AppendLine($"Can only be read ({readOnly.Count}):")
        .AppendJoin(Environment.NewLine, readOnly.Select(line => "  " + line)).AppendLine()
        .AppendLine()
        .AppendLine($"Not checked, as they can't be read without changing something ({notReadable.Count}):")
        .AppendJoin(Environment.NewLine, notReadable.Select(line => "  " + line)).AppendLine()
        .AppendLine()
        .AppendLine($"Not supported, or no answer ({unsupported.Count}):")
        .AppendJoin(Environment.NewLine, unsupported.Select(line => "  " + line)).AppendLine();

    var file = Path.Combine(desktop, $"JabraSettings - {Safe(device.Name)}.txt");
    await File.WriteAllTextAsync(file, report.ToString());
    Console.WriteLine($"  {changeable.Count} can be changed, {readOnly.Count} read only, {unsupported.Count} not supported. Saved to {file}");
}

Console.WriteLine("Done.");

// The kit keeps background threads running, so the program ends here rather than waiting for them.
Environment.Exit(0);
return 0;

static string? ReadPartnerKey()
{
    var path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BluetoothAudioManager",
        "settings.json");
    if (!File.Exists(path))
    {
        return null;
    }

    using var json = JsonDocument.Parse(File.ReadAllText(path));
    foreach (var setting in json.RootElement.EnumerateObject())
    {
        if (string.Equals(setting.Name, "JabraPartnerKey", StringComparison.OrdinalIgnoreCase)
            && setting.Value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(setting.Value.GetString()))
        {
            return setting.Value.GetString();
        }
    }

    return null;
}

static string Show(PropertyValue value) =>
    value switch
    {
        IntegerPropertyValue number => number.Value.ToString(),
        BooleanPropertyValue flag => flag.Value ? "on" : "off",
        _ => value.ToString() ?? "",
    };

static string Kind(IProperty property) =>
    property.IsExecutable ? "command" : property.IsWriteOnly ? "write only" : property.IsWatchable ? "event" : "unknown";

static string Short(Exception exception) =>
    exception.Message.ReplaceLineEndings(" ") is { Length: > 120 } message ? message[..120] + "…" : exception.Message.ReplaceLineEndings(" ");

static string Safe(string name) =>
    string.Concat(name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
