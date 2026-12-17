using BluetoothAudioManager.Core.Enums;

namespace BluetoothAudioManager.Core.Models;

/// <summary>
/// A Jabra headset's sound settings as Jabra's kit reads them. Each is null when the headset doesn't have it,
/// or doesn't let it be changed, so only the ones it has are shown. PauseOnHearThrough is whether music stops during
/// HearThrough rather than mixing with the sound around you, and is null when the headset doesn't say.
/// </summary>
public sealed record JabraSoundSettings(JabraSoundMode? Mode, int? HearThroughLevel, bool? Sidetone, bool? PauseOnHearThrough = null)
{
    /// <summary>The lowest HearThrough level, which lets in the least of the sound around you.</summary>
    public const int LowestHearThroughLevel = -12;

    /// <summary>The highest HearThrough level, which lets in the most of the sound around you.</summary>
    public const int HighestHearThroughLevel = 6;

    /// <summary>The level a headset starts at.</summary>
    public const int DefaultHearThroughLevel = 0;

    /// <summary>Whether the headset has any of these settings.</summary>
    public bool HasAny => Mode is not null || HearThroughLevel is not null || Sidetone is not null || PauseOnHearThrough is not null;
}
