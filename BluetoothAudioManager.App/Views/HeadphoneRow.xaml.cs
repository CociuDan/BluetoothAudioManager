using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BluetoothAudioManager.App.Enums;
using BluetoothAudioManager.App.Helpers;
using BluetoothAudioManager.App.Models;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Interfaces;
using BluetoothAudioManager.Core.Models;
using BluetoothAudioManager.Core.Services;
using BluetoothAudioManager.Shared.Extensions;

namespace BluetoothAudioManager.App.Views;

/// <summary>
/// An audio device other than AirPods with pods: its picture, or its buds and case for earbuds, connection buttons, and
/// its volume. A battery badge and settings appear only if Windows reports a level for it.
/// </summary>
public partial class HeadphoneRow : UserControl, IDisposable
{
    private readonly IAudioDeviceConnection _connection;
    private readonly AppSettings _settings;
    private readonly LowBatteryWatcher _lowBatteryWatcher = new();
    private readonly DispatcherTimer _batteryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Func<Task<BatteryReading?>> _readBattery;
    private readonly Func<ImageSource> _picture;
    private readonly JabraHeadsets _jabra;
    private readonly bool _isEarbuds;
    private string _title;
    private bool _reportsBattery;
    private DeviceSettingsLayout _settingsLayout;

    // Pause on HearThrough was changed while the headset was off, so it's set on the headset once it can be.
    private bool _pausePending;

    // The sound settings shown are the ones last saved, as the headset has not answered with its own yet.
    private bool _soundUnread;

    /// <param name="picture">Gets the headphones picture for the current theme, shown unless earbud pictures are given.</param>
    /// <param name="earbuds">For earbuds, their buds and case, shown like the AirPods instead of a single picture.</param>
    /// <param name="connection">Follows the device. The row disposes of it.</param>
    /// <param name="readBattery">Reads the device's battery level and whether it's charging. A null reading or level means it doesn't report one.</param>
    /// <param name="jabra">Jabra's kit, which gives a Jabra headset its sound settings, found by the row's title.</param>
    public HeadphoneRow(
        string deviceName,
        string title,
        Func<ImageSource> picture,
        EarbudPictures? earbuds,
        AppSettings settings,
        IAudioDeviceConnection connection,
        Func<Task<BatteryReading?>> readBattery,
        JabraHeadsets jabra)
    {
        InitializeComponent();

        DeviceName = deviceName;
        _title = title;
        _settings = settings;
        _connection = connection;
        _readBattery = readBattery;
        _picture = picture;
        _jabra = jabra;
        _isEarbuds = earbuds is not null;
        Header.Title = title;
        ShowCurrentPicture();
        if (earbuds is not null)
        {
            LeftBudPicture.Source = earbuds.Left;
            RightBudPicture.Source = earbuds.Right;
            CasePicture.Source = earbuds.Case;
        }

        ShowPictures(true);

        var saved = SavedLowBattery;
        BatterySetting.Show(saved.Enabled, saved.Level);
        BatterySetting.Changed += OnLowBatteryChanged;
        SoundSetting.ModeChanged += mode => ChangeSoundAsync(() => _jabra.SetSoundModeAsync(_title, mode, SoundSetting.PauseOnHearThrough)).Forget();
        SoundSetting.PauseChanged += OnPauseOnHearThroughChanged;
        SoundSetting.LevelChanged += level => ChangeSoundAsync(() => _jabra.SetHearThroughLevelAsync(_title, level)).Forget();
        SoundSetting.SidetoneChanged += on => ChangeSoundAsync(() => _jabra.SetSidetoneAsync(_title, on)).Forget();
        Header.SettingsClicked += () => ShowSettings(!SettingsOpen);
        Header.StateChanged += OnStateChanged;
        Header.DragStarted += () => DragStarted?.Invoke();
        _batteryTimer.Tick += (_, _) => RefreshBatteryAsync().Forget();

        Header.Follow(_connection);
        VolumeControl.Follow(new DeviceVolume(_connection.Matches), title, _settings, DeviceName);
        _batteryTimer.Start();
    }

    /// <summary>Raised with the title and message to show when the battery runs low.</summary>
    public event Action<string, string>? LowBatteryAlert;

    /// <summary>Raised when the user presses on the drag handle, to start dragging the row to another place.</summary>
    public event Action? DragStarted;

    /// <summary>Raised when the settings open or close, or grow to show a Jabra headset's sound settings, as the row's height changes.</summary>
    public event Action? SettingsResized;

    /// <summary>Raised when the device connects or disconnects.</summary>
    public event Action? ConnectionChanged;

    public string DeviceName { get; }

    public bool IsConnected => Header.State == DeviceConnectionState.Connected;

    /// <summary>Whether the row shows its settings, in place of its pictures and volume, under them or beside the pictures.</summary>
    public bool SettingsOpen => SettingsArea.Visibility == Visibility.Visible;

    /// <summary>
    /// Where the settings show: in place of the pictures and volume, or always, under the volume or beside smaller
    /// pictures. Always shown, they have no settings button, and show whenever it would, connected or not.
    /// </summary>
    public DeviceSettingsLayout SettingsLayout
    {
        set
        {
            _settingsLayout = value;
            Header.ShowSettings = CanShowSettings && !SettingsAlwaysShown;
            ShowCompact(value == DeviceSettingsLayout.Beside);
            PlaceSettings();
            ShowSettings(SettingsAlwaysShown && CanShowSettings);
        }
    }

    /// <summary>Shows or hides the divider above the row. Its space stays either way, so every row is the same height.</summary>
    public bool ShowDivider
    {
        set => Divider.Visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>Shows the row lifted off the list while it's dragged. Its divider fades, so the row keeps its height.</summary>
    public bool Lifted
    {
        set
        {
            Panel.SetZIndex(this, value ? 1 : 0);
            LiftedCard.Apply(Card, value);
            Divider.Opacity = value ? 0 : 1;
        }
    }

    /// <summary>
    /// The title shown and used in alerts, for when a better name than the Windows one becomes known.
    /// The picture is chosen again with it, as the better name can have a picture of its own.
    /// </summary>
    public string Title
    {
        get => _title;
        set
        {
            if (value == _title)
                return;

            _title = value;
            Header.Title = value;
            ShowCurrentPicture();
        }
    }

    // A device has settings once it reports a battery level, or if it's a Jabra headset whose sound settings were read
    // before, so they show even when it's off from the start.
    private bool CanShowSettings => _reportsBattery || SavedSound is not null;

    private bool SettingsAlwaysShown => _settingsLayout != DeviceSettingsLayout.BehindButton;

    private DeviceLowBattery SavedLowBattery =>
        _settings.DeviceLowBattery.GetValueOrDefault(DeviceName) ?? new DeviceLowBattery();

    private JabraSoundSettings? SavedSound => _settings.JabraLastSoundSettings.GetValueOrDefault(DeviceName);

    // Earbuds show their level under the buds, and headphones under their picture.
    private BatteryBadge LevelBadge => _isEarbuds ? EarbudsBadge : Badge;

    /// <summary>Checks the output again, along with its volume, as Windows adds and removes outputs as devices connect.</summary>
    public void RefreshOutputState()
    {
        Header.RefreshOutputStateAsync().Forget();
        VolumeControl.Refresh();
    }

    /// <summary>Shows the picture for the current theme, as AirPods Max have one for each.</summary>
    public void ShowCurrentPicture() => Picture.Source = _picture();

    /// <summary>Checks the connection now, rather than waiting for the next regular check.</summary>
    public void RefreshConnection() => Header.CheckNow();

    /// <summary>
    /// Opens or closes the settings. With them always shown, the pictures and volume stay, and opening
    /// reads the headset's settings again, as when the window shows.
    /// </summary>
    public void ShowSettings(bool open)
    {
        var replacesPictures = open && !SettingsAlwaysShown;
        SettingsArea.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        VolumeControl.Visibility = replacesPictures ? Visibility.Collapsed : Visibility.Visible;
        ShowPictures(!replacesPictures);
        Header.SettingsOpen = replacesPictures;
        if (!open)
            SoundSetting.Visibility = Visibility.Collapsed;
        else if (SoundSetting.Visibility != Visibility.Visible && SavedSound is not null)
        {
            // The values last read show straight away, so the row has its full height while the headset is asked.
            _soundUnread = true;
            ShowSound(SavedSound, offline: !IsConnected);
        }

        SettingsResized?.Invoke();
        if (open)
            ShowSoundSettingsAsync().Forget();
    }

    /// <summary>Shows the settings again if they're always shown, such as when the window shows after being hidden.</summary>
    public void ShowAlwaysShownSettings()
    {
        if (SettingsAlwaysShown && CanShowSettings)
            ShowSettings(true);
    }

    /// <summary>Reads the battery now, rather than waiting for the next regular check.</summary>
    public async Task RefreshBatteryAsync()
    {
        BatteryReading? reading = null;

        // Jabra's kit can find a headset a while after it connects, so its dimmed settings are read again until it does.
        if (IsConnected && SettingsOpen && SoundSetting.Offline)
            ShowSoundSettingsAsync().Forget();

        if (IsConnected)
        {
            try
            {
                reading = await _readBattery();
            }
            catch (Exception)
            {
                // Treated the same as a device that doesn't report a level.
            }
        }

        if (reading?.Percent is not { } percent)
        {
            LevelBadge.Clear();
            return;
        }

        if (!_reportsBattery)
        {
            _reportsBattery = true;
            Header.ShowSettings = !SettingsAlwaysShown;
            if (SettingsAlwaysShown && !SettingsOpen)
                ShowSettings(true);

            // The badge's space is kept from the start, so showing it doesn't change the row's height.
            LevelBadge.Visibility = Visibility.Visible;
        }

        var now = DateTimeOffset.Now;
        LevelBadge.Show(new TrackedBattery(percent, reading.IsCharging, now), now);

        var saved = SavedLowBattery;
        if (saved.Enabled && _lowBatteryWatcher.UpdatePart(_title, reading, saved.Level) is { } message)
            LowBatteryAlert?.Invoke($"{_title} battery low", message);
    }

    // Read each time the settings open, as the headset's own buttons can change them meanwhile. While the headset is off,
    // the values last read from it show dimmed instead.
    private async Task ShowSoundSettingsAsync()
    {
        if (!IsConnected)
        {
            ShowSound(SavedSound, offline: true);
            return;
        }

        var settings = await _jabra.ReadSoundSettingsAsync(_title);
        if (settings is not { HasAny: true })
        {
            // Not found by Jabra's kit yet, or not a Jabra headset: anything read from it stays until it's found.
            if (SoundSetting.Visibility != Visibility.Visible || _soundUnread)
                ShowSound(SavedSound, offline: true);

            return;
        }

        if (_pausePending && settings.Mode is not null)
        {
            _pausePending = false;
            var pause = _settings.JabraPauseOnHearThrough.GetValueOrDefault(DeviceName);
            if (await _jabra.SetPauseOnHearThroughAsync(_title, pause, settings.Mode == JabraSoundMode.HearThrough))
                settings = settings with { PauseOnHearThrough = pause };
        }

        // A headset that doesn't say whether music stops uses the choice saved for it, as long as it has HearThrough to apply it to.
        if (settings is { PauseOnHearThrough: null, Mode: not null })
            settings = settings with { PauseOnHearThrough = _settings.JabraPauseOnHearThrough.GetValueOrDefault(DeviceName) };

        _soundUnread = false;
        RememberSound(settings);

        // The headset may have disconnected while it was asked.
        ShowSound(settings, offline: !IsConnected);
    }

    // Shows the settings, or hides them if there are none, as long as the settings are still open.
    private void ShowSound(JabraSoundSettings? settings, bool offline)
    {
        if (!SettingsOpen)
            return;

        if (settings is not { HasAny: true })
        {
            if (SoundSetting.Visibility != Visibility.Visible)
                return;

            SoundSetting.Visibility = Visibility.Collapsed;
            SettingsResized?.Invoke();
            return;
        }

        // While the headset is off, whether music stops is the choice saved for it, which may have changed since.
        if (offline && settings.Mode is not null && _settings.JabraPauseOnHearThrough.TryGetValue(DeviceName, out var pause))
            settings = settings with { PauseOnHearThrough = pause };

        var before = SoundSetting.Parts;
        SoundSetting.Show(settings);
        SoundSetting.Offline = offline;
        SoundSetting.Visibility = Visibility.Visible;

        // Only when the height can change, as resizing also scrolls to settings opened with the button.
        if (SoundSetting.Parts != before)
            SettingsResized?.Invoke();
    }

    // Saved only when they change, as they're read each time the settings open.
    private void RememberSound(JabraSoundSettings settings)
    {
        if (settings == SavedSound)
            return;

        _settings.JabraLastSoundSettings[DeviceName] = settings;
        _settings.Save();
    }

    // Saved as the app's own choice. While the headset is off, it's set on the headset the next time its settings are read.
    private void OnPauseOnHearThroughChanged(bool pause)
    {
        _settings.JabraPauseOnHearThrough[DeviceName] = pause;
        _settings.Save();
        if (SoundSetting.Offline)
        {
            _pausePending = true;
            return;
        }

        var inHearThrough = SoundSetting.Mode == JabraSoundMode.HearThrough;
        ChangeSoundAsync(() => _jabra.SetPauseOnHearThroughAsync(_title, pause, inHearThrough)).Forget();
    }

    // If the headset refuses a change, the settings show what it has instead. A change it takes is remembered, to show while it's off.
    private async Task ChangeSoundAsync(Func<Task<bool>> change)
    {
        if (await change())
            RememberSound(SoundSetting.Current);
        else if (SettingsOpen)
            await ShowSoundSettingsAsync();
    }

    // Smaller pictures, and no case for earbuds, which leaves room for the settings beside them.
    private void ShowCompact(bool compact)
    {
        Header.Compact = compact;
        SoundSetting.Compact = compact;
        BatterySetting.Compact = compact;

        var pictureHeight = compact ? 72 : 96;
        Picture.Height = LeftBudPicture.Height = RightBudPicture.Height = pictureHeight;
        BudsRow.Height = new GridLength(pictureHeight + 8);
        EarbudsArea.Height = pictureHeight + 34;
        CasePicture.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CaseColumn.Width = new GridLength(compact ? 0 : 130);
        Grid.SetColumnSpan(EarbudsArea, compact ? 1 : 2);
    }

    // Moves the settings to their place: beside the pictures, under the volume, or above it, where they replace the pictures.
    private void PlaceSettings()
    {
        ((Panel)SettingsArea.Parent).Children.Remove(SettingsArea);
        switch (_settingsLayout)
        {
            case DeviceSettingsLayout.Beside:
                PictureRow.Children.Add(SettingsArea);
                Grid.SetColumn(SettingsArea, 1);
                SettingsArea.Margin = new Thickness(20, 0, 0, 0);
                break;
            case DeviceSettingsLayout.Below:
                RowPanel.Children.Add(SettingsArea);
                SettingsArea.Margin = new Thickness(22, 12, 0, 0);
                break;
            default:
                RowPanel.Children.Insert(RowPanel.Children.IndexOf(VolumeControl), SettingsArea);
                SettingsArea.Margin = new Thickness(22, 0, 0, 0);
                break;
        }

        SettingsArea.MinHeight = SettingsAlwaysShown ? 0 : 172;
    }

    // Shows the earbuds layout or the single picture, whichever this row uses, or neither while settings are open.
    private void ShowPictures(bool show)
    {
        PictureArea.Visibility = show && !_isEarbuds ? Visibility.Visible : Visibility.Collapsed;
        EarbudsArea.Visibility = show && _isEarbuds ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStateChanged(DeviceConnectionState state)
    {
        // Settings stay open as the device connects or disconnects, and the headset's own ones are dimmed while it's off.
        // They only close once the device is no longer paired.
        if (state == DeviceConnectionState.NotPaired)
            ShowSettings(false);
        else if (SettingsAlwaysShown && CanShowSettings)
            ShowSettings(true);
        else if (SettingsOpen)
            ShowSoundSettingsAsync().Forget();

        VolumeControl.Refresh();
        RefreshBatteryAsync().Forget();
        ConnectionChanged?.Invoke();
    }

    private void OnLowBatteryChanged(bool enabled, int level)
    {
        _settings.DeviceLowBattery[DeviceName] = new DeviceLowBattery { Enabled = enabled, Level = level };
        _settings.Save();
        _lowBatteryWatcher.Reset();
    }

    public void Dispose()
    {
        _batteryTimer.Stop();
        Header.Stop();
        VolumeControl.Dispose();
        _connection.Dispose();
    }
}
