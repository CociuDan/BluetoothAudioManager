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
    /// <param name="pauseOnHearThrough">For HearThrough, whether music stops rather than mixing with the sound around you.</param>
    public static string ToKit(JabraSoundMode mode, bool pauseOnHearThrough = true) =>
        mode switch
        {
            JabraSoundMode.Anc => "anc",
            JabraSoundMode.HearThrough => pauseOnHearThrough ? "hearThrough" : "hearThroughMix",
            _ => "off",
        };

    /// <summary>Whether music stops in this HearThrough mode, or null for a mode that isn't HearThrough.</summary>
    public static bool? PausesMusic(string? name) =>
        name switch
        {
            "hearThrough" => true,
            "hearThroughMix" => false,
            _ => null,
        };
}
