using BluetoothAudioManager.Core.Enums;

namespace BluetoothAudioManager.Core.Helpers;

/// <summary>Turns the sound mode names Jabra's kit uses into the app's sound modes, and back.</summary>
public static class JabraSoundModes
{
    /// <returns>The sound mode, or null for a name the app doesn't know.</returns>
    /// <remarks>HearThrough mixed with music counts as HearThrough, as the app only offers the three modes.</remarks>
    public static JabraSoundMode? FromKit(string? name) =>
        name switch
        {
            "off" => JabraSoundMode.Off,
            "anc" => JabraSoundMode.Anc,
            "hearThrough" or "hearThroughMix" => JabraSoundMode.HearThrough,
            _ => null,
        };

    /// <summary>The name Jabra's kit uses for the sound mode.</summary>
    public static string ToKit(JabraSoundMode mode) =>
        mode switch
        {
            JabraSoundMode.Anc => "anc",
            JabraSoundMode.HearThrough => "hearThrough",
            _ => "off",
        };
}
