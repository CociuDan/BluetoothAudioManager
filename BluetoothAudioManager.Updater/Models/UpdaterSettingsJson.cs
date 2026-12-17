using System.Text.Json.Serialization;

namespace BluetoothAudioManager.Updater.Models;

/// <summary>
/// Reads and writes <see cref="UpdaterSettings"/> with code made when building, as the updater is trimmed when published,
/// which leaves out what reading JSON by reflection would need.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UpdaterSettings))]
internal sealed partial class UpdaterSettingsJson : JsonSerializerContext;
