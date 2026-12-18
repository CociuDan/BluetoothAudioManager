using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BluetoothAudioManager.App.Models;
using BluetoothAudioManager.App.Services;
using BluetoothAudioManager.Shared.Enums;
using BluetoothAudioManager.Shared.Extensions;
using BluetoothAudioManager.Shared.Models;

namespace BluetoothAudioManager.App.Views;

/// <summary>
/// The app's settings: the theme, starting with the system, where the window opens, updates, and how see-through the window is. Changes apply straight away and are saved.
/// </summary>
public partial class AppSettingsPanel : UserControl
{
    // The Updates row's button, through its steps: it checks, then offers Install, which prepares and installs.
    private const string CheckNowText = "Check now";
    private const string CheckingText = "Checking…";
    private const string InstallText = "Install";
    private const string InstallingText = "Installing…";
    private const string RestartText = "Restart";
    private const string RestartingText = "Restarting…";
    private const string ButtonStyle = "FlatButtonStyle";
    private const string AccentButtonStyle = "AccentFlatButtonStyle";

    // The Theme dropdown's items, in the order the XAML lists them.
    private const int DarkIndex = 0;
    private const int LightIndex = 1;

    private static readonly TimeSpan StageCheckEvery = TimeSpan.FromMilliseconds(500);

    private AppSettings? _settings;
    private bool _showing;

    // The newer version found or ready, which Install gets, whether it's already prepared, and while the button is
    // greyed out on a step.
    private string? _offeredVersion;
    private bool _updateReady;
    private bool _working;
    private string? _updateProblem;

    public AppSettingsPanel()
    {
        InitializeComponent();
    }

    /// <summary>The updater to ask about checking automatically, set by the app. Without one, that setting isn't shown.</summary>
    internal AppUpdater? Updater { get; set; }

    /// <summary>Raised after the theme changes, for anything that has to be swapped by hand, such as pictures.</summary>
    public event Action? ThemeChanged;

    /// <summary>Raised with the new setting after Remember app position is turned on or off.</summary>
    public event Action<bool>? RememberPositionChanged;

    /// <summary>Raised after Blue icon when connected is turned on or off.</summary>
    public event Action? BlueIconChanged;

    /// <summary>Raised after Always show device settings is turned on or off.</summary>
    public event Action? AlwaysShowSettingsChanged;

    /// <summary>Raised after Compact mode is turned on or off.</summary>
    public event Action? CompactModeChanged;

    /// <summary>Raised when Restart is clicked, to switch to the ready version.</summary>
    public event Action? UpdateClicked;

    /// <summary>Shows the current settings. Start with the System is read again, as the tray menu and Task Manager can change it too.</summary>
    public void Show(AppSettings settings)
    {
        _settings = settings;
        _showing = true;
        ThemeBox.SelectedIndex = settings.UseLightTheme ? LightIndex : DarkIndex;
        BlueIconToggle.IsChecked = settings.BlueIconWhenConnected;
        AlwaysShowSettingsToggle.IsChecked = settings.AlwaysShowDeviceSettings;
        CompactModeToggle.IsChecked = settings.CompactMode;
        StartupToggle.IsChecked = StartupRegistration.IsEnabled;
        RememberPositionToggle.IsChecked = settings.RememberPosition;
        TransparencySlider.Value = WindowBackdrop.ClampTransparency(settings.Transparency);
        _showing = false;
        UpdateText();
        ShowAutomaticUpdatesAsync().Forget();

        // A step left greyed out, such as Installing… when the install had to wait, starts again from what the updater
        // says now.
        _working = false;
        _updateProblem = null;
        ShowUpdates();
        ShowUpdaterStatusAsync().Forget();
    }

    /// <summary>Offers Restart for a version the updater has ready, which switches to it without installing first.</summary>
    public void ShowUpdateReady(string version)
    {
        _offeredVersion = version;
        _updateReady = true;
        ShowUpdates();
    }

    /// <summary>Changes the update action back to checking, once the ready version is dismissed.</summary>
    public void ShowUpdateDismissed()
    {
        _offeredVersion = null;
        _updateReady = false;
        ShowUpdates();
    }

    /// <summary>Offers Restart again, after the app couldn't restart onto the ready version.</summary>
    public void ShowRestartFailed()
    {
        _working = false;
        _updateProblem = _offeredVersion is { } version ? $"Couldn't restart onto version {version}" : null;
        ShowUpdates();
    }

    private void ShowUpdates()
    {
        UpdatesRow.Visibility = Updater?.IsInstalled == true ? Visibility.Visible : Visibility.Collapsed;
        VersionText.Text = _updateProblem
            ?? (_offeredVersion is { } version
                ? $"Version {version} is {(_updateReady ? "ready" : "available")}"
                : $"Version {Updater?.CurrentVersion}");

        // While a step runs, the button shows it.
        if (_working)
            return;

        var offered = _offeredVersion is not null;
        CheckNowButton.Content = offered ? _updateReady ? RestartText : InstallText : CheckNowText;
        CheckNowButton.Style = (Style)FindResource(offered ? AccentButtonStyle : ButtonStyle);
        CheckNowButton.IsEnabled = true;
    }

    private void ShowWorking(string step)
    {
        _working = true;
        CheckNowButton.Content = step;
        CheckNowButton.Style = (Style)FindResource(ButtonStyle);
        CheckNowButton.IsEnabled = false;
    }

    private void CheckNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_offeredVersion is null)
            CheckNowAsync().Forget();
        else if (_updateReady)
            Restart();
        else
            InstallAsync().Forget();
    }

    // Only looks on GitHub. A newer version is then offered with Install, and nothing is downloaded until it's clicked.
    private async Task CheckNowAsync()
    {
        if (Updater is null || _working)
            return;

        _updateProblem = null;
        ShowWorking(CheckingText);
        var status = await Updater.FindAsync();
        _working = false;

        // Found while the updater was already getting it ready by itself, which is followed until it's ready.
        if (status.State == UpdateState.Preparing)
            ShowUpdaterStatusAsync().Forget();
        else
            ShowStatus(status);
    }

    // Downloads, checks and unpacks the new version beside the app. Restart then switches to it.
    private async Task InstallAsync()
    {
        if (Updater is null || _working || _offeredVersion is not { } version)
            return;

        _updateProblem = null;
        ShowWorking(InstallingText);
        var status = await Updater.PrepareAsync();
        _working = false;
        if (status is { State: UpdateState.Ready, Version: { } readyVersion })
        {
            _offeredVersion = readyVersion;
            _updateReady = true;
        }
        else
        {
            _updateProblem = $"Couldn't get version {version} ready";
        }

        ShowUpdates();
    }

    // The app closes once the updater takes it, so this stays until then, unless the restart fails, which offers Restart
    // again. Opening settings again shows the button as it is now, if the restart has to wait.
    private void Restart()
    {
        if (_working || !_updateReady)
            return;

        _updateProblem = null;
        ShowWorking(RestartingText);
        UpdateClicked?.Invoke();
    }

    // What the updater has now, such as a version found from the tray menu, or one it's preparing by itself, which shows
    // as Installing… until it's ready.
    private async Task ShowUpdaterStatusAsync()
    {
        if (Updater is null || !Updater.IsInstalled || _working)
            return;

        var status = await Updater.StatusNowAsync();
        if (status.State == UpdateState.Preparing)
        {
            ShowWorking(InstallingText);
            while (status.State == UpdateState.Preparing)
            {
                await Task.Delay(StageCheckEvery);
                status = await Updater.StatusNowAsync();
            }

            _working = false;
        }

        // A failed answer here only means the updater couldn't be asked, which isn't worth a message.
        if (status.State != UpdateState.Failed)
            ShowStatus(status);
        else
            ShowUpdates();
    }

    private void ShowStatus(UpdateStatus status)
    {
        switch (status)
        {
            case { State: UpdateState.Ready, Version: { } version }:
                _offeredVersion = version;
                _updateReady = true;
                break;
            case { State: UpdateState.Available or UpdateState.Preparing, Version: { } version }:
                _offeredVersion = version;
                _updateReady = false;
                break;
            case { State: UpdateState.Failed }:
                _updateProblem = "Couldn't check for updates";
                break;
            default:
                _offeredVersion = null;
                _updateReady = false;
                break;
        }

        ShowUpdates();
    }

    // Asked of the updater each time, as someone else on the PC may have changed it. Hidden if it can't be asked.
    private async Task ShowAutomaticUpdatesAsync()
    {
        var on = Updater is null ? null : await Updater.IsAutomaticAsync();
        AutomaticUpdatesRow.Visibility = on is null ? Visibility.Collapsed : Visibility.Visible;
        AutomaticUpdatesToggle.IsChecked = on == true;
        UpdateText();
    }

    private void AutomaticUpdatesToggle_Click(object sender, RoutedEventArgs e) => SetAutomaticUpdatesAsync().Forget();

    private async Task SetAutomaticUpdatesAsync()
    {
        var on = AutomaticUpdatesToggle.IsChecked == true;
        UpdateText();
        AutomaticUpdatesToggle.IsEnabled = false;

        // Put back if the updater didn't take it.
        if (Updater is null || !await Updater.SetAutomaticAsync(on))
        {
            AutomaticUpdatesToggle.IsChecked = !on;
            UpdateText();
        }

        AutomaticUpdatesToggle.IsEnabled = true;
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settings is null || _showing)
            return;

        _settings.UseLightTheme = ThemeBox.SelectedIndex == LightIndex;
        _settings.Save();
        WindowBackdrop.IsLight = _settings.UseLightTheme;
        ThemeChanged?.Invoke();
    }

    private void StartupToggle_Click(object sender, RoutedEventArgs e) => SetStartWithSystemAsync().Forget();

    private async Task SetStartWithSystemAsync()
    {
        StartupToggle.IsEnabled = false;
        UpdateText();

        // Shows what actually happened, such as when the updater couldn't undo Task Manager turning it off for everyone.
        StartupToggle.IsChecked = await StartupRegistration.SetEnabledAsync(StartupToggle.IsChecked == true);
        StartupToggle.IsEnabled = true;
        UpdateText();
    }

    private void BlueIconToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
            return;

        _settings.BlueIconWhenConnected = BlueIconToggle.IsChecked == true;
        _settings.Save();
        UpdateText();
        BlueIconChanged?.Invoke();
    }

    private void AlwaysShowSettingsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
            return;

        _settings.AlwaysShowDeviceSettings = AlwaysShowSettingsToggle.IsChecked == true;
        _settings.Save();
        UpdateText();
        AlwaysShowSettingsChanged?.Invoke();
    }

    private void CompactModeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
            return;

        _settings.CompactMode = CompactModeToggle.IsChecked == true;
        _settings.Save();
        UpdateText();
        CompactModeChanged?.Invoke();
    }

    private void RememberPositionToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
            return;

        _settings.RememberPosition = RememberPositionToggle.IsChecked == true;
        _settings.Save();
        UpdateText();
        RememberPositionChanged?.Invoke(_settings.RememberPosition);
    }

    private void TransparencySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settings is null || _showing)
            return;

        UpdateText();
        _settings.Transparency = (int)TransparencySlider.Value;
        _settings.Save();
        WindowBackdrop.Transparency = _settings.Transparency;
    }

    // The wheel moves the slider a step, rather than scrolling the window behind it.
    private void TransparencySlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        TransparencySlider.Value += Math.Sign(e.Delta) * TransparencySlider.TickFrequency;
        e.Handled = true;
    }

    private void UpdateText()
    {
        BlueIconText.Text = BlueIconToggle.IsChecked == true ? "On" : "Off";
        AlwaysShowSettingsText.Text = AlwaysShowSettingsToggle.IsChecked == true ? "On" : "Off";

        var compact = CompactModeToggle.IsChecked == true;
        CompactModeText.Text = compact ? "On" : "Off";
        AlwaysShowSettingsRow.IsEnabled = !compact;
        AlwaysShowSettingsRow.Opacity = compact ? 0.5 : 1;

        StartupText.Text = StartupToggle.IsChecked == true ? "On" : "Off";
        RememberPositionText.Text = RememberPositionToggle.IsChecked == true ? "On" : "Off";
        AutomaticUpdatesText.Text = AutomaticUpdatesToggle.IsChecked == true ? "On" : "Off";
        TransparencyText.Text = TransparencySlider.Value == 0 ? "Solid" : $"{TransparencySlider.Value:0}%";
    }
}
