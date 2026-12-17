using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;
using BluetoothAudioManager.App.Enums;
using BluetoothAudioManager.Shared.Enums;
using BluetoothAudioManager.Shared.Extensions;
using BluetoothAudioManager.Shared.Helpers;
using BluetoothAudioManager.Shared.Models;

namespace BluetoothAudioManager.App.Services;

/// <summary>
/// Asks the updater service about updates. The service checks GitHub, downloads and installs them,
/// as only it can change Program Files. A build that wasn't installed has no service to ask.
/// </summary>
internal sealed class AppUpdater : IDisposable
{
    // Answers longer than this, such as release notes, are cut short in the log.
    private const int LoggedReplyLength = 80;

    private static readonly TimeSpan AskEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(3);

    // The updater checks the downloaded installer before it answers, and gets the version ready again first if it
    // restarted since, so this can take as long as preparing.
    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(10);

    // Only asks GitHub, so it answers quickly.
    private static readonly TimeSpan FindTimeout = TimeSpan.FromMinutes(1);

    // Downloads and unpacks the new version before answering, which can take a while.
    private static readonly TimeSpan PrepareTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ReleaseNotesTimeout = TimeSpan.FromSeconds(15);

    // Dismissing waits for any check under way, then deletes the prepared files.
    private static readonly TimeSpan DismissTimeout = TimeSpan.FromSeconds(30);

    private readonly DispatcherTimer _timer = new() { Interval = AskEvery };
    private string? _announced;
    private string? _lastStatusOutcome;
    private UpdateStatus? _readyStatus;

    public AppUpdater()
    {
        _timer.Tick += (_, _) => AnnounceStatusAsync().Forget();
    }

    /// <summary>Raised with the new version once the updater has it downloaded and ready to install.</summary>
    public event Action<string>? UpdateReady;

    /// <summary>Raised with the version when a check finds a newer one, before anything is downloaded.</summary>
    public event Action<string>? UpdateAvailable;

    /// <summary>Whether this is the installed app, which the updater keeps up to date.</summary>
    public bool IsInstalled { get; } = InstallLayout.IsInstalledApp();

    /// <summary>
    /// The installed version, such as 0.0.3, or null for a build that wasn't installed. Read from the app itself,
    /// as just after an update the registry gets the new version a moment after the app opens.
    /// </summary>
    public string? CurrentVersion =>
        IsInstalled ? Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? InstallLayout.InstalledVersion : null;

    /// <summary>The version the updater has ready to install, or null if there's none yet.</summary>
    public string? ReadyVersion => _readyStatus?.Version;

    /// <summary>Starts asking the updater regularly whether it has a new version ready.</summary>
    public void Start()
    {
        if (!IsInstalled)
            return;

        _timer.Start();
        AnnounceStatusAsync().Forget();
    }

    /// <summary>
    /// Asks the updater to look on GitHub now, without downloading anything. A newer version comes back as available,
    /// or as ready if the updater already got it ready by itself, which is announced as usual. A dismissed version
    /// is found again, as someone asked, and stops being dismissed.
    /// </summary>
    public async Task<UpdateStatus> FindAsync()
    {
        var status = UpdaterPipe.Parse(await SendAsync(UpdaterPipe.FindCommand, FindTimeout));
        _announced = null;
        Announce(status);
        return status;
    }

    /// <summary>
    /// Asks the updater to download, check and unpack the newer version, for Install. Answers once it's ready, or
    /// with the failure. Use <see cref="StatusNowAsync"/> meanwhile to follow it.
    /// </summary>
    public async Task<UpdateStatus> PrepareAsync()
    {
        var status = UpdaterPipe.Parse(await SendAsync(UpdaterPipe.PrepareCommand, PrepareTimeout));
        Announce(status);
        return status;
    }

    /// <summary>
    /// Dismisses the ready version: the updater deletes its files and doesn't offer it again until a newer one comes out or someone checks.
    /// Returns whether the updater did it. If not, the version is announced again, as it's still there.
    /// </summary>
    public async Task<bool> DismissAsync(string version)
    {
        _readyStatus = null;
        var dismissed = IsInstalled
            && await SendAsync($"{UpdaterPipe.DismissCommand} {version}", DismissTimeout) == UpdaterPipe.OkReply;
        if (!dismissed)
            _announced = null;

        return dismissed;
    }

    /// <summary>
    /// Asks the updater how far it is right now, such as preparing a new version for install, without waiting for it.
    /// A build that wasn't installed has nothing to ask.
    /// </summary>
    public async Task<UpdateStatus> StatusNowAsync() =>
        IsInstalled ? await StatusAsync() : new UpdateStatus(UpdateState.None);

    /// <summary>Reads the latest published release notes through the updater, which has access to the private repository.</summary>
    public async Task<(string Version, string Notes)?> LatestReleaseNotesAsync()
    {
        if (!IsInstalled)
            return null;

        if (_readyStatus is { State: UpdateState.Ready, Version: { } version, Notes: { } notes })
            return (version, notes);

        var reply = await SendAsync(UpdaterPipe.ReleaseNotesCommand, ReleaseNotesTimeout);
        return UpdaterPipe.ParseReleaseNotes(reply);
    }

    /// <summary>
    /// Asks the updater to install the ready version. It waits for the app to close, then opens it again,
    /// so the caller closes the app straight after this returns true.
    /// </summary>
    /// <param name="showWindow">Whether the window opens again, as it was showing.</param>
    public async Task<InstallOutcome> InstallAsync(bool showWindow)
    {
        var command = showWindow ? $"{UpdaterPipe.InstallCommand} {UpdaterPipe.ShowWindowOption}" : UpdaterPipe.InstallCommand;
        return await SendAsync(command, InstallTimeout) switch
        {
            UpdaterPipe.OkReply => InstallOutcome.Started,
            null => InstallOutcome.NoAnswer,
            _ => InstallOutcome.Refused,
        };
    }

    /// <summary>Whether the updater checks for updates by itself, or null if it can't be asked, such as in a build that wasn't installed.</summary>
    public async Task<bool?> IsAutomaticAsync()
    {
        if (!IsInstalled)
            return null;

        return await SendAsync(UpdaterPipe.AutomaticCommand, QuickTimeout) switch
        {
            UpdaterPipe.OnOption => true,
            UpdaterPipe.OffOption => false,
            _ => null,
        };
    }

    /// <summary>Turns checking by itself on or off, for everyone on the PC. Returns whether the updater did it.</summary>
    public async Task<bool> SetAutomaticAsync(bool on)
    {
        var command = $"{UpdaterPipe.AutomaticCommand} {(on ? UpdaterPipe.OnOption : UpdaterPipe.OffOption)}";
        return await SendAsync(command, QuickTimeout) == UpdaterPipe.OkReply;
    }

    private async Task<UpdateStatus> StatusAsync() =>
        UpdaterPipe.Parse(await SendAsync(UpdaterPipe.StatusCommand, QuickTimeout));

    private async Task AnnounceStatusAsync() => Announce(await StatusAsync());

    // Every question is logged with its answer and how long it took, apart from the regular status question while its
    // answer, or why there was none, stays the same, which would only fill the log.
    private async Task<string?> SendAsync(string command, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        string? problem = null;
        var reply = await UpdaterPipe.SendAsync(command, timeout, found => problem = found);

        var isStatus = command == UpdaterPipe.StatusCommand;
        var outcome = problem ?? reply;
        var unchangedStatus = isStatus && outcome == _lastStatusOutcome;
        if (isStatus)
            _lastStatusOutcome = outcome;

        if (!unchangedStatus)
        {
            AppLog.Write(problem is null
                ? $"Asked the updater \"{command}\": it answered \"{Shorten(reply)}\" in {timer.ElapsedMilliseconds} ms."
                : $"Asked the updater \"{command}\": {problem}, after {timer.ElapsedMilliseconds} ms.");
        }

        return reply;
    }

    private static string? Shorten(string? reply) =>
        reply is { Length: > LoggedReplyLength } ? $"{reply[..LoggedReplyLength]}…" : reply;

    // Each ready version is announced once. A found one is passed on each time, as it only names the tray menu's item.
    // A version that isn't newer than this app is never offered: just after an update, an updater that hasn't been
    // replaced yet may still call the version that was just installed ready.
    private void Announce(UpdateStatus status)
    {
        if (status.Version is { } offered && !Versions.IsNewer(offered, CurrentVersion))
        {
            AppLog.Write($"The updater offered version {offered}, which isn't newer than this app, so it wasn't shown.");
            status = new UpdateStatus(UpdateState.None);
        }

        _readyStatus = status.State == UpdateState.Ready ? status : null;
        if (status is { State: UpdateState.Available, Version: { } available })
            UpdateAvailable?.Invoke(available);

        if (status is { State: UpdateState.Ready, Version: { } version } && version != _announced)
        {
            _announced = version;
            UpdateReady?.Invoke(version);
        }
    }

    public void Dispose() => _timer.Stop();
}
