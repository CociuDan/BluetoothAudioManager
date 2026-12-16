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
    private const string CheckingText = "Checking…";

    // The Theme dropdown's items, in the order the XAML lists them.
    private const int DarkIndex = 0;
    private const int LightIndex = 1;

    private static readonly TimeSpan StageCheckEvery = TimeSpan.FromMilliseconds(500);

    private AppSettings? _settings;
    private bool _showing;
    private bool _checking;
    private bool _updateReady;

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

    /// <summary>Raised when the ready update is chosen for installation.</summary>
    public event Action? UpdateClicked;

    /// <summary>Raised when Check now finds a ready update.</summary>
    public event Action<string>? UpdateFoundByCheck;

    /// <summary>Shows the current settings. Start with the System is read again, as the tray menu and Task Manager can change it too.</summary>
    public void Show(AppSettings settings)
    {
        _settings = settings;
        _showing = true;
        ThemeBox.SelectedIndex = settings.UseLightTheme ? LightIndex : DarkIndex;
        StartupToggle.IsChecked = StartupRegistration.IsEnabled;
        RememberPositionToggle.IsChecked = settings.RememberPosition;
        TransparencySlider.Value = WindowBackdrop.ClampTransparency(settings.Transparency);
        _showing = false;
        UpdateText();
        ShowAutomaticUpdatesAsync().Forget();
        ShowUpdates();
        FollowWorkInProgressAsync().Forget();
    }

    private void ShowUpdates()
    {
        VersionText.Text = $"Version {Updater?.CurrentVersion}";
        UpdatesRow.Visibility = Updater?.IsInstalled == true && !_updateReady
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>Changes the update action to installation once the updater has a ready version.</summary>
    public void ShowUpdateReady()
    {
        _updateReady = true;
        CheckNowButton.Content = "Update now";
        ShowUpdates();
    }

    /// <summary>Changes the update action back to checking, once the ready version is dismissed.</summary>
    public void ShowUpdateDismissed()
    {
        _updateReady = false;
        if (!_checking)
            CheckNowButton.Content = "Check now";

        ShowUpdates();
    }

    private void CheckNowButton_Click(object sender, RoutedEventArgs e) => CheckNowAsync().Forget();

    private async Task CheckNowAsync()
    {
        if (Updater is null || _checking)
            return;

        if (_updateReady)
        {
            UpdateClicked?.Invoke();
            return;
        }

        _checking = true;
        CheckNowButton.IsEnabled = false;
        CheckNowButton.Content = CheckingText;

        // The check answers once a new version is prepared for install, so meanwhile the button says how far it got.
        var check = Updater.CheckNowAsync();
        while (await Task.WhenAny(check, Task.Delay(StageCheckEvery)) != check)
            ShowStage(await Updater.StatusNowAsync());

        FinishWorking(await check, foundByCheck: true);
    }

    // A version the updater started preparing by itself shows the same way, until it's ready.
    private async Task FollowWorkInProgressAsync()
    {
        if (Updater is null || _checking || _updateReady)
            return;

        var status = await Updater.StatusNowAsync();
        if (status.State != UpdateState.Preparing)
            return;

        _checking = true;
        CheckNowButton.IsEnabled = false;
        while (status.State == UpdateState.Preparing)
        {
            ShowStage(status);
            await Task.Delay(StageCheckEvery);
            status = await Updater.StatusNowAsync();
        }

        // Announced by the app's regular look at the updater, as it found it by itself.
        FinishWorking(status, foundByCheck: false);
    }

    private void ShowStage(UpdateStatus status)
    {
        CheckNowButton.Content = status.State == UpdateState.Preparing ? "Preparing for install…" : CheckingText;
    }

    private void FinishWorking(UpdateStatus status, bool foundByCheck)
    {
        if (status is { State: UpdateState.Ready, Version: { } version })
        {
            ShowUpdateReady();
            if (foundByCheck)
                UpdateFoundByCheck?.Invoke(version);
        }

        CheckNowButton.Content = _updateReady ? "Update now" : "Check now";
        CheckNowButton.IsEnabled = true;
        _checking = false;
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
        StartupText.Text = StartupToggle.IsChecked == true ? "On" : "Off";
        RememberPositionText.Text = RememberPositionToggle.IsChecked == true ? "On" : "Off";
        AutomaticUpdatesText.Text = AutomaticUpdatesToggle.IsChecked == true ? "On" : "Off";
        TransparencyText.Text = TransparencySlider.Value == 0 ? "Solid" : $"{TransparencySlider.Value:0}%";
    }
}
