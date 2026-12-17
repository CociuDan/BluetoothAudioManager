using System.IO.Pipes;
using System.Text;
using BluetoothAudioManager.Shared.Enums;
using BluetoothAudioManager.Shared.Models;

namespace BluetoothAudioManager.Shared.Helpers;

/// <summary>
/// How the app talks to the updater service: one line asked, one line answered, over a local named pipe.
/// The app can only ask for the status, a check, getting a found version ready, the install or dismissal of what the updater downloaded and checked
/// itself, release notes, whether it checks by itself, or to start the app with the system again, so nothing can use
/// the updater to run files of its own choosing.
/// </summary>
public static class UpdaterPipe
{
    public const string PipeName = "BluetoothAudioManager.Updater";

    /// <summary>Answers with the status, including whether a new version is being prepared for install.</summary>
    public const string StatusCommand = "status";

    /// <summary>Checks GitHub now, downloads any update, then answers with the status.</summary>
    public const string CheckCommand = "check";

    /// <summary>
    /// Checks GitHub now without downloading anything, and answers with the status: available with the newer version, or
    /// ready if that version is already prepared. A dismissed version is offered again, as someone asked.
    /// </summary>
    public const string FindCommand = "find";

    /// <summary>Downloads, checks and unpacks the newer version, as a check does, then answers with the status.</summary>
    public const string PrepareCommand = "prepare";

    /// <summary>Reads the latest release notes from GitHub.</summary>
    public const string ReleaseNotesCommand = "release-notes";

    /// <summary>Installs the ready update once the app closes, then opens it again. Answers ok, or with the status if nothing is ready.</summary>
    public const string InstallCommand = "install";

    /// <summary>Added after install, to open the app again with its window showing.</summary>
    public const string ShowWindowOption = "window";

    /// <summary>
    /// Followed by a version, dismisses it: deletes its downloaded and unpacked files, and doesn't download or offer it
    /// again until a newer version comes out or the app asks for a check. Answers ok.
    /// </summary>
    public const string DismissCommand = "dismiss";

    /// <summary>
    /// Alone, answers whether the updater checks for updates by itself: on or off.
    /// Followed by on or off, changes it for everyone on the PC, and answers ok.
    /// </summary>
    public const string AutomaticCommand = "automatic";

    /// <summary>
    /// Followed by on or off, turns starting the app with the system on or off for everyone on the PC, the same record
    /// Task Manager's Startup apps tab keeps, which needs administrator rights the app doesn't have, and answers ok.
    /// It only changes the app's own entry there.
    /// </summary>
    public const string StartupCommand = "startup";

    public const string OnOption = "on";
    public const string OffOption = "off";

    public const string OkReply = "ok";
    public const string ReleaseNotesUnavailableReply = "unavailable";

    private const string NoneReply = "none";
    private const string ReadyReply = "ready";
    private const string FailedReply = "failed";
    private const string PreparingReply = "preparing";
    private const string AvailableReply = "available";

    // Older updaters reported downloading on its own, before preparing. Read as preparing, in case one answers.
    private const string DownloadingReply = "downloading";

    public static string Format(UpdateStatus status)
    {
        return status.State switch
        {
            UpdateState.Ready when status.Version is { } version && status.Notes is { } notes =>
                $"{ReadyReply} {FormatReleaseNotes(version, notes)}",
            UpdateState.Ready when status.Version is { } version => $"{ReadyReply} {version}",
            UpdateState.Ready => FailedReply,
            UpdateState.Preparing when status.Version is { } version => $"{PreparingReply} {version}",
            UpdateState.Available when status.Version is { } version => $"{AvailableReply} {version}",
            UpdateState.None => NoneReply,
            _ => FailedReply,
        };
    }

    public static UpdateStatus Parse(string? reply)
    {
        var parts = (reply ?? "").Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts is [ReadyReply, var readyData])
        {
            if (ParseReleaseNotes(readyData) is { } release)
                return new UpdateStatus(UpdateState.Ready, release.Version, release.Notes);

            return new UpdateStatus(UpdateState.Ready, readyData);
        }

        return parts switch
        {
            [PreparingReply or DownloadingReply, var version] => new UpdateStatus(UpdateState.Preparing, version),
            [AvailableReply, var version] => new UpdateStatus(UpdateState.Available, version),
            [NoneReply] => new UpdateStatus(UpdateState.None),
            _ => new UpdateStatus(UpdateState.Failed),
        };
    }

    public static string FormatReleaseNotes(string version, string notes) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{version}\n{notes}"));

    public static (string Version, string Notes)? ParseReleaseNotes(string? reply)
    {
        if (string.IsNullOrEmpty(reply) || reply == ReleaseNotesUnavailableReply)
            return null;

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(reply));
            var separator = decoded.IndexOf('\n');
            return separator > 0 ? (decoded[..separator], decoded[(separator + 1)..]) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Sends one line to the updater and returns its answer, or null if the updater isn't there or doesn't answer in time.</summary>
    /// <param name="onProblem">Told why there's no answer, such as the updater not running, for the caller's log.</param>
    public static async Task<string?> SendAsync(string line, TimeSpan timeout, Action<string>? onProblem = null)
    {
        using var cancel = new CancellationTokenSource(timeout);
        var step = "connecting to the updater";
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(cancel.Token);

            step = "sending the request";
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(line.AsMemory(), cancel.Token);

            step = "waiting for the answer";
            var reply = await reader.ReadLineAsync(cancel.Token);
            if (reply is null)
                onProblem?.Invoke("the updater closed the connection without answering");

            return reply;
        }
        catch (OperationCanceledException)
        {
            // While connecting, this usually means the updater service isn't running.
            onProblem?.Invoke($"no answer within {timeout.TotalSeconds:0} s, while {step}");
            return null;
        }
        catch (Exception exception)
        {
            onProblem?.Invoke($"failed while {step}: {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }
}
