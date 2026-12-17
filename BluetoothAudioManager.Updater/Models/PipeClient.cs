namespace BluetoothAudioManager.Updater.Models;

/// <summary>The program asking the updater something, as Windows reports it, not as the program says.</summary>
/// <param name="SessionId">The Windows session it runs in, where the app is opened again after an update.</param>
/// <param name="ExecutablePath">Its program file, or null if it couldn't be read.</param>
/// <param name="ProcessId">Its process, or 0 if Windows didn't say.</param>
/// <param name="Problem">Why it couldn't be fully identified, for the log, or null if it was.</param>
public sealed record PipeClient(uint SessionId, string? ExecutablePath, uint ProcessId = 0, string? Problem = null)
{
    /// <summary>Who asked, for the log.</summary>
    public string Description =>
        $"process {ProcessId} in session {SessionId}, {ExecutablePath ?? "program unknown"}{(Problem is null ? "" : $" ({Problem})")}";
}
