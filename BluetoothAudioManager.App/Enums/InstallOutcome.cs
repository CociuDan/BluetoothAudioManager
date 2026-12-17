namespace BluetoothAudioManager.App.Enums;

/// <summary>How the updater answered a request to install.</summary>
public enum InstallOutcome
{
    /// <summary>The updater took it, and waits for the app to close.</summary>
    Started,

    /// <summary>The updater answered but didn't install, such as when the version wasn't ready. Its log says why.</summary>
    Refused,

    /// <summary>The updater couldn't be reached or didn't answer in time, such as when its service isn't running.</summary>
    NoAnswer,
}
