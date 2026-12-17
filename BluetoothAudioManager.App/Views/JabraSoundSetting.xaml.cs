using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Models;

namespace BluetoothAudioManager.App.Views;

/// <summary>
/// A Jabra headset's sound mode, HearThrough level, whether music stops during HearThrough, and sidetone.
/// Each shows only if the headset has it.
/// </summary>
public partial class JabraSoundSetting : UserControl
{
    // The headset is told the level once the slider stops moving, rather than at every step of a drag.
    private readonly DispatcherTimer _levelTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private JabraSoundMode? _mode;
    private bool _showing;

    public JabraSoundSetting()
    {
        InitializeComponent();

        _levelTimer.Tick += (_, _) =>
        {
            _levelTimer.Stop();
            LevelChanged?.Invoke((int)LevelSlider.Value);
        };

        // Added here because the slider changes its value while it's being created.
        LevelSlider.ValueChanged += (_, _) => OnLevelMoved();
    }

    /// <summary>Raised when the user picks a sound mode.</summary>
    public event Action<JabraSoundMode>? ModeChanged;

    /// <summary>Raised with the HearThrough level once the user stops moving the slider.</summary>
    public event Action<int>? LevelChanged;

    /// <summary>Raised when the user chooses whether music stops during HearThrough.</summary>
    public event Action<bool>? PauseChanged;

    /// <summary>Raised when the user turns sidetone on or off.</summary>
    public event Action<bool>? SidetoneChanged;

    /// <summary>The sound mode shown, or null if the headset doesn't have one.</summary>
    public JabraSoundMode? Mode => _mode;

    /// <summary>Whether music stops during HearThrough, as the switch shows it.</summary>
    public bool PauseOnHearThrough => PauseToggle.IsChecked == true;

    /// <summary>Shows the headset's settings, hiding the ones it doesn't have.</summary>
    public void Show(JabraSoundSettings settings)
    {
        _showing = true;
        _levelTimer.Stop();

        ModeArea.Visibility = settings.Mode is not null ? Visibility.Visible : Visibility.Collapsed;
        LevelArea.Visibility = settings.HearThroughLevel is not null ? Visibility.Visible : Visibility.Collapsed;
        PauseArea.Visibility = settings.PauseOnHearThrough is not null ? Visibility.Visible : Visibility.Collapsed;
        SidetoneArea.Visibility = settings.Sidetone is not null ? Visibility.Visible : Visibility.Collapsed;

        LevelSlider.Value = settings.HearThroughLevel ?? JabraSoundSettings.DefaultHearThroughLevel;
        SidetoneToggle.IsChecked = settings.Sidetone == true;
        PauseToggle.IsChecked = settings.PauseOnHearThrough == true;
        _showing = false;

        ShowMode(settings.Mode);
        ShowSwitches();
    }

    private void AncButton_Click(object sender, RoutedEventArgs e) => PickMode(JabraSoundMode.Anc);

    private void HearThroughButton_Click(object sender, RoutedEventArgs e) => PickMode(JabraSoundMode.HearThrough);

    private void OffButton_Click(object sender, RoutedEventArgs e) => PickMode(JabraSoundMode.Off);

    private void PauseToggle_Click(object sender, RoutedEventArgs e)
    {
        ShowSwitches();
        PauseChanged?.Invoke(PauseOnHearThrough);
    }

    private void SidetoneToggle_Click(object sender, RoutedEventArgs e)
    {
        ShowSwitches();
        SidetoneChanged?.Invoke(SidetoneToggle.IsChecked == true);
    }

    private void LevelSlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (LevelSlider.IsEnabled)
            LevelSlider.Value += Math.Sign(e.Delta) * LevelSlider.TickFrequency;

        e.Handled = true;
    }

    private void LevelLabels_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var share = (JabraSoundSettings.DefaultHearThroughLevel - LevelSlider.Minimum) / (LevelSlider.Maximum - LevelSlider.Minimum);
        DefaultLabel.Margin = new Thickness(Math.Max(0, LevelLabels.ActualWidth * share - DefaultLabel.ActualWidth / 2), 0, 0, 0);
    }

    private void PickMode(JabraSoundMode mode)
    {
        if (mode == _mode)
            return;

        ShowMode(mode);
        ModeChanged?.Invoke(mode);
    }

    private void OnLevelMoved()
    {
        if (_showing)
            return;

        _levelTimer.Stop();
        _levelTimer.Start();
    }

    // The chosen mode is in the accent color. The level and pausing only apply to HearThrough, so they're dimmed in the other modes.
    private void ShowMode(JabraSoundMode? mode)
    {
        _mode = mode;
        AncButton.Style = StyleFor(mode == JabraSoundMode.Anc);
        HearThroughButton.Style = StyleFor(mode == JabraSoundMode.HearThrough);
        OffButton.Style = StyleFor(mode == JabraSoundMode.Off);

        var levelApplies = mode is null or JabraSoundMode.HearThrough;
        LevelSlider.IsEnabled = levelApplies;
        LevelArea.Opacity = levelApplies ? 1 : 0.5;
        PauseToggle.IsEnabled = levelApplies;
        PauseArea.Opacity = levelApplies ? 1 : 0.5;
    }

    private void ShowSwitches()
    {
        PauseText.Text = PauseOnHearThrough ? "On" : "Off";
        SidetoneText.Text = SidetoneToggle.IsChecked == true ? "On" : "Off";
    }

    private Style StyleFor(bool chosen) => (Style)FindResource(chosen ? "AccentFlatButtonStyle" : "FlatButtonStyle");
}
