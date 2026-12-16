using System.Windows;
using System.Windows.Threading;
using BluetoothAudioManager.App.Services;
using BluetoothAudioManager.App.Views;
using BluetoothAudioManager.Shared.Enums;
using BluetoothAudioManager.Shared.Extensions;
using BluetoothAudioManager.Shared.Helpers;

namespace BluetoothAudioManager.App;

/// <summary>Runs the app from the system tray, keeping a single copy open and up to date.</summary>
public partial class App : Application
{
    private const string InstanceName = "BluetoothAudioManager.SingleInstance";
    private const string ShowRequestName = "BluetoothAudioManager.ShowRequest";

    private static readonly TimeSpan PausedMediaCheck = TimeSpan.FromSeconds(1);

    private Mutex? _instance;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showRequestWait;
    private MainWindow? _window;
    private TrayIcon? _trayIcon;
    private AppUpdater? _updater;
    private UpdateNotification? _updateNotification;
    private DispatcherTimer? _updateWait;
    private bool _installing;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Started by the system as someone signs in, which it skips while turned off in the app or Task Manager.
        var fromWindowsStartup = e.Args.Contains(StartupRegistration.StartupArgument);

        StartupRegistration.RemoveOldPersonalSettingsIfInstalled();

        _instance = new Mutex(true, InstanceName, out var isFirstCopy);
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowRequestName);

        if (!isFirstCopy)
        {
            _showRequest.Set();
            Shutdown();
            return;
        }

        var showWindow = !fromWindowsStartup && !e.Args.Contains(StartupRegistration.TrayArgument);
        StartupLog.Mark(e.Args.Contains(InstallLayout.UpdatedArgument) ? "Started after an update" : "Started");
        // A downloaded update only installs when someone clicks Update now, never by itself as the app starts.
        _updater = new AppUpdater();

        StartupLog.Mark("Asked the updater");
        _window = new MainWindow();
        StartupLog.Mark("Window made");
        _window.ContentRendered += (_, _) => StartupLog.Mark("Window shown");
        _window.UseUpdater(_updater);
        _trayIcon = new TrayIcon(_window.Toggle, ExitApp, InstallUpdate, CheckForUpdates, _updater.CurrentVersion);
        _updateNotification = new UpdateNotification(InstallUpdate, _window.ShowAndFocus);
        _window.LowBatteryAlert += _trayIcon.ShowNotification;
        _window.TrayIconBlueChanged += _trayIcon.ShowBlue;
        _window.UpdateClicked += InstallUpdate;
        _window.UpdateDismissed += DismissUpdate;
        _updater.UpdateReady += OnUpdateReady;
        _updater.UpdateAvailable += version => _trayIcon.ShowAvailable(version);
        _window.StartMonitoring();
        StartupLog.Mark("Devices watched");
        _showRequestWait = ThreadPool.RegisterWaitForSingleObject(
            _showRequest,
            (_, _) => Dispatcher.BeginInvoke(() => _window.ShowAndFocus()),
            null,
            Timeout.Infinite,
            false);

        if (showWindow)
            _window.ShowAndFocus();

        _updater.Start();
        StartupLog.Mark("Ready in the tray");
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _window?.AllowClose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updateWait?.Stop();
        _showRequestWait?.Unregister(null);
        _updateNotification?.Dispose();
        _trayIcon?.Dispose();
        _updater?.Dispose();
        _showRequest?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void OnUpdateReady(string version)
    {
        _trayIcon?.ShowUpdate(version);
        _window?.ShowUpdateReady(version);
        // _updateNotification?.Show(version);
    }

    // The tray menu stops offering it straight away. If the updater couldn't be reached, the files stay, and the
    // update is offered again on its next look at the updater, within a minute.
    private void DismissUpdate(string version) => DismissUpdateAsync(version).Forget();

    private async Task DismissUpdateAsync(string version)
    {
        _trayIcon?.HideUpdate();
        if (_updater is not null && !await _updater.DismissAsync(version))
            StartupLog.Write($"The updater didn't confirm dismissing version {version}.");
    }

    private void CheckForUpdates() => CheckForUpdatesAsync().Forget();

    private async Task CheckForUpdatesAsync()
    {
        if (_updater is null)
            return;

        var status = await _updater.FindAsync();

        // A ready version is announced by the tray menu and the window, as usual.
        switch (status)
        {
            case { State: UpdateState.Available, Version: { } version }:
                _trayIcon?.ShowInformation("Update available", $"Version {version} is available. Right-click this icon and choose Install {version} to get it.");
                break;
            case { State: UpdateState.None }:
                _trayIcon?.ShowInformation("No update", $"Version {_updater.CurrentVersion} is the latest.");
                break;
            case { State: UpdateState.Failed }:
                _trayIcon?.ShowInformation("Couldn't check for updates", "Check your internet connection and try again later.");
                break;
        }
    }

    private void InstallUpdate() => InstallUpdateAsync().Forget();

    /// <summary>
    /// Asks the updater to install the downloaded version, then closes, and the updater opens the app again.
    /// Only the app restarts: Windows keeps the headphones connected, the sound output and whatever is playing,
    /// as the app holds none of them.
    /// </summary>
    private async Task InstallUpdateAsync()
    {
        if (_window is null || _updater is null || _installing)
            return;

        // Restarting would forget media that ear detection paused, so it wouldn't resume when the pods go back in.
        // The update waits until it has.
        if (_window.HasPausedMedia)
        {
            if (_updateWait is null)
            {
                _updateWait = new DispatcherTimer { Interval = PausedMediaCheck };
                _updateWait.Tick += (_, _) => InstallUpdate();
                _updateWait.Start();
            }

            return;
        }

        _updateWait?.Stop();
        _updateWait = null;
        _installing = true;

        StartupLog.Write("Update now chosen.");

        // A version only found by a check, such as from the tray menu's Install item, is got ready first.
        if (_updater.ReadyVersion is null && (await _updater.PrepareAsync()).State != UpdateState.Ready)
        {
            _installing = false;
            _trayIcon?.ShowInformation("Couldn't update", "The new version couldn't be downloaded. Check your internet connection and try again later.");
            return;
        }

        if (await _updater.InstallAsync(_window.IsVisible))
        {
            StartupLog.Write("The updater took the update, so the app closes.");
            ExitApp();
            return;
        }

        _installing = false;
        _trayIcon?.ShowInformation("Couldn't update", "The updater didn't respond. Try again in a moment.");
    }

    private void ExitApp()
    {
        _window?.AllowClose();
        _window?.Close();
        Shutdown();
    }
}
