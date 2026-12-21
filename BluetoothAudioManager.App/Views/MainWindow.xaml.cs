using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BluetoothAudioManager.App.Enums;
using BluetoothAudioManager.App.Helpers;
using BluetoothAudioManager.App.Models;
using BluetoothAudioManager.App.Services;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Helpers;
using BluetoothAudioManager.Core.Interfaces;
using BluetoothAudioManager.Core.Models;
using BluetoothAudioManager.Core.Services;
using BluetoothAudioManager.Shared.Extensions;

namespace BluetoothAudioManager.App.Views;

public partial class MainWindow : Window
{
    // While the window is hidden, how often the AirPods batteries are checked, for low battery alerts, and how long each
    // check listens for them. Broadcasts arrive many times a second, and handling all of them is most
    // of what the app does, so it only listens all the time while the window is open or ear detection needs it.
    private static readonly TimeSpan HiddenCheckEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HiddenScanLength = TimeSpan.FromSeconds(15);

    // Pairing a device or plugging in an adapter raises several events in a row, and Windows may still be adding the
    // device's details during them, so the list is read once they've settled.
    private static readonly TimeSpan DeviceChangeWait = TimeSpan.FromSeconds(1);

    // Clicking the tray icon first takes focus from the window, hiding it, so this stops that click reopening it.
    private static readonly TimeSpan ClickAwayGrace = TimeSpan.FromMilliseconds(500);
    private const double CornerGap = 12;
    private const double TitleBarHeight = 32;
    private const double WindowEdges = 2;
    private const double NoDevicesHeight = 240;
    private const int DefaultVisibleRows = 2;
    private const string AirPodsOrderKey = "AirPods";

    // How long a dropped row takes to settle, and other rows take to slide aside while one is dragged.
    private static readonly TimeSpan ReorderDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ShiftDuration = TimeSpan.FromMilliseconds(150);

    private readonly AirPodsMonitor _monitor = new();
    private readonly DeviceConnectionMonitor _airPodsConnection = new(name => PairedAudioDevices.IsAirPodsWithPods(name));
    private readonly List<HeadphoneRow> _otherRows = [];
    private readonly HashSet<HeadphoneRow> _usbAdapterRows = [];
    private readonly JabraHeadsets _jabra = new();
    private readonly BatteryTracker _tracker = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly EarDetector _earDetector = new();
    private readonly LowBatteryWatcher _lowBatteryWatcher = new();
    private readonly MemoryTrimmer _memoryTrimmer = new();
    private DefaultOutputWatcher? _outputWatcher;
    private AppUpdater? _updater;
    private readonly DispatcherTimer _earDetectionTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly SemaphoreSlim _earActionGate = new(1, 1);
    private (bool Left, bool Right)? _lastInEar;
    private IReadOnlyList<string> _pausedApps = [];
    private readonly DispatcherTimer _hiddenCheckTimer = new() { Interval = HiddenCheckEvery };
    private readonly DispatcherTimer _scanStopTimer = new() { Interval = HiddenScanLength };
    private readonly DispatcherTimer _deviceChangeTimer = new() { Interval = DeviceChangeWait };
    private PairedDeviceWatcher? _pairedWatcher;
    private bool _scanning;
    private bool _refreshingDevices;
    private bool _refreshAgain;
    private bool _devicesShownOnce;
    private bool _hasAirPods;
    private bool _placed;
    private double _smallestHeight;
    private double _allDevicesHeight;

    // The devices' layout changed on the Settings page, which covers them, so the window is sized once they show again.
    private bool _layoutNeedsRoom;
    private DateTimeOffset _lastHiddenByClickAway;
    private bool _closeAllowed;
    private bool? _trayIconBlue;
    private string? _loggedConnections;
    private string? _airPodsName;
    private string? _readyUpdateVersion;

    // Set when a version became ready while Settings hid the bar, so the window makes room for it once they close.
    private bool _updateBarNeedsRoom;
    private AirPodsFamily? _airPodsFamily;
    private UIElement? _draggedRow;
    private List<UIElement> _dragRows = [];
    private List<double> _dragTops = [];
    private readonly Dictionary<UIElement, double> _dragShifts = [];
    private TranslateTransform _draggedSlide = new();
    private int _draggedIndex;
    private int _dropIndex;
    private double _dragStartY;

    private bool CanShowBattery =>
        AirPodsHeader.State is not (null or DeviceConnectionState.Disconnected);

    private bool NeedsScanning =>
        IsVisible || (_settings.EarDetectionEnabled && AirPodsHeader.State == DeviceConnectionState.Connected);

    /// <summary>Raised with the title and message to show when a battery runs low.</summary>
    public event Action<string, string>? LowBatteryAlert;

    /// <summary>Raised when Update now is clicked in the update bar.</summary>
    public event Action? UpdateClicked;

    /// <summary>Raised with the version when the update bar's X dismisses it.</summary>
    public event Action<string>? UpdateDismissed;

    /// <summary>
    /// Raised with whether the tray icon's Bluetooth symbol should be blue, when that changes: with Blue icon when
    /// connected on, while any headphones are connected.
    /// </summary>
    public event Action<bool>? TrayIconBlueChanged;

    /// <summary>Whether ear detection paused media that it will resume when the pods go back in.</summary>
    public bool HasPausedMedia => _pausedApps.Count > 0;

    // The update bar's height with its margin, when it's showing.
    private double UpdateBarHeight
    {
        get
        {
            if (UpdateBar.Visibility != Visibility.Visible)
                return 0;

            UpdateBar.Measure(new Size(Width - WindowEdges, double.PositiveInfinity));
            return UpdateBar.DesiredSize.Height;
        }
    }

    public MainWindow()
    {
        // Before the window is built, so it never appears in the other theme.
        WindowBackdrop.IsLight = _settings.UseLightTheme;
        InitializeComponent();
        WindowBackdrop.Transparency = _settings.Transparency;
        WindowBackdrop.Follow(this, Surface);

        _monitor.StatusReceived += status => Dispatcher.BeginInvoke(() => OnStatusReceived(status));
        _monitor.ScanFailed += error => Dispatcher.BeginInvoke(() => OnScanFailed($"Bluetooth scanning stopped: {error}. Reopen this window to try again."));
        AirPodsHeader.StateChanged += OnAirPodsStateChanged;
        _hiddenCheckTimer.Tick += (_, _) => CheckWhileHidden();
        _scanStopTimer.Tick += (_, _) => OnHiddenScanEnded();
        _deviceChangeTimer.Tick += (_, _) =>
        {
            _deviceChangeTimer.Stop();
            RefreshDevicesAsync().Forget();
        };

        // Sized again once the theme has styled everything, because sizes measured before that can be too small.
        Loaded += (_, _) =>
        {
            SizeToDevices();
            PositionWindow();
        };

        AirPodsHeader.SettingsClicked += ToggleSettings;
        AppSettingsView.ThemeChanged += () => _otherRows.ForEach(row => row.ShowCurrentPicture());
        AppSettingsView.RememberPositionChanged += OnRememberPositionChanged;
        AppSettingsView.BlueIconChanged += UpdateTrayIcon;
        AppSettingsView.AlwaysShowSettingsChanged += OnSettingsLayoutChanged;
        AppSettingsView.CompactModeChanged += OnSettingsLayoutChanged;
        AppSettingsView.UpdateClicked += () => UpdateClicked?.Invoke();
        // While a device is dragged, the area holding the devices has the mouse, so these follow it to the drop.
        AirPodsHeader.DragStarted += () => StartDrag(AirPodsSection);
        DevicesArea.MouseMove += (_, e) => MoveDrag(e.GetPosition(DevicesPanel));
        DevicesArea.MouseLeftButtonUp += (_, _) => EndDrag(drop: true);
        DevicesArea.LostMouseCapture += (_, _) => EndDrag(drop: false);

        // Closed on hiding, so the window always reopens showing the batteries.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                // Always shown, they stay, so the window opens at its full height instead of growing once they're back.
                if (!SettingsAlwaysShown)
                {
                    ShowSettings(false);
                    _otherRows.ForEach(row => row.ShowSettings(false));
                }

                ShowAppSettings(false);
                ShowListEditor(false);
                _hiddenCheckTimer.Start();
                UpdateScanning();
                _memoryTrimmer.Schedule();
            }
            else
            {
                _memoryTrimmer.Cancel();
                _hiddenCheckTimer.Stop();
                UpdateScanning();
                RefreshDevicesAsync().Forget();
                Refresh();
                ShowAlwaysShownSettings();
                SizeToNewLayout();
            }
        };
        ShowEarDetectionSetting();
        AirPodsLowBattery.Show(_settings.LowBatteryEnabled, _settings.LowBatteryLevel);
        AirPodsLowBattery.Changed += OnAirPodsLowBatteryChanged;
        ApplySettingsLayout();

        Deactivated += (_, _) => OnClickedAway();
        Closing += (_, e) =>
        {
            if (!_closeAllowed)
            {
                e.Cancel = true;
                Hide();
            }
        };
        Closed += (_, _) =>
        {
            _hiddenCheckTimer.Stop();
            _scanStopTimer.Stop();
            _earDetectionTimer.Stop();
            _memoryTrimmer.Cancel();
            AirPodsHeader.Stop();
            AirPodsVolume.Dispose();
            _monitor.Dispose();
            _airPodsConnection.Dispose();
            _otherRows.ForEach(row => row.Dispose());
            _outputWatcher?.Dispose();
            _deviceChangeTimer.Stop();
            _pairedWatcher?.Dispose();
            _jabra.Dispose();
        };
    }

    /// <summary>Starts following the devices, whether or not the window is showing.</summary>
    public void StartMonitoring()
    {
        // Starting in the tray, the first scan is one of the checks made while hidden, and what starting up loaded beyond
        // what the app needs afterwards is given back. The timers start first, so the AirPods state arriving doesn't stop
        // that scan straight away.
        if (!IsVisible)
        {
            _hiddenCheckTimer.Start();
            _scanStopTimer.Start();
            _memoryTrimmer.Schedule();
        }

        StartScanning();
        AirPodsHeader.Follow(_airPodsConnection);
        AirPodsVolume.Follow(new DeviceVolume(_airPodsConnection.Matches), PairedAudioDevices.AirPodsName, _settings, AirPodsOrderKey);
        RefreshDevicesAsync().Forget();
        WatchOutput();
        WatchPairings();
        StartJabraAsync().Forget();
        _earDetectionTimer.Tick += (_, _) => RunEarDetectionAsync().Forget();
        _earDetectionTimer.Start();
    }

    /// <summary>Shows the window, or hides it if it's showing.</summary>
    public void Toggle()
    {
        if (IsVisible)
            Hide();
        else if (DateTimeOffset.Now - _lastHiddenByClickAway >= ClickAwayGrace)
            ShowAndFocus();
    }

    /// <summary>
    /// Shows the window in the bottom-right corner above the taskbar, or where it was last dragged to
    /// if Remember app position is on, and brings it to the front.
    /// </summary>
    public void ShowAndFocus()
    {
        ArrangeRows();
        SizeToDevices();
        PositionWindow();
        DevicesScroller.ScrollToTop();
        Show();
        Activate();

        // Activate alone can leave the window behind whatever has the focus, such as the taskbar's hidden icons the
        // click came from. Clicking the tray icon lets this app take the foreground, which also closes those icons, as
        // they hide once they lose it. The window is always on top too, like Windows' own tray flyouts, and hides when
        // anything else is clicked.
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Lets the window really close, for when the app exits or Windows shuts down.</summary>
    public void AllowClose() => _closeAllowed = true;

    /// <summary>Gives the settings the updater to ask whether it checks for updates by itself.</summary>
    internal void UseUpdater(AppUpdater updater)
    {
        _updater = updater;
        AppSettingsView.Updater = updater;
        ReleaseNotesButton.IsEnabled = updater.IsInstalled;
    }

    /// <summary>Shows the bar offering to install a downloaded update.</summary>
    public void ShowUpdateReady(string version)
    {
        _readyUpdateVersion = version;
        AppSettingsView.ShowUpdateReady(version);
        UpdateText.Text = $"Version {version} is ready";
        ShowUpdateBar();

        if (AppSettingsArea.Visibility == Visibility.Visible)
            _updateBarNeedsRoom = true;
        else if (IsVisible)
            SizeToDevices();
    }

    /// <summary>Offers Restart again in Settings, after the app couldn't restart onto the ready version.</summary>
    public void ShowRestartFailed() => AppSettingsView.ShowRestartFailed();

    private async Task RefreshDevicesAsync()
    {
        // A change during a read may have come too late for it, so the list is read once more afterwards.
        if (_refreshingDevices)
        {
            _refreshAgain = true;
            return;
        }

        _refreshingDevices = true;

        try
        {
            ShowDevices(await PairedAudioDevices.FindAsync());
        }
        catch (Exception)
        {
            // The list stays as it is until the next change or the window opens.
        }
        finally
        {
            _refreshingDevices = false;
        }

        if (_refreshAgain)
        {
            _refreshAgain = false;
            RefreshDevicesAsync().Forget();
        }
    }

    private void ShowDevices(IReadOnlyList<PairedAudioDevice> devices)
    {
        // Every pair of AirPods with pods shares the one AirPods row; anything else gets a row of its own.
        var airPods = devices.Where(device => PairedAudioDevices.IsAirPodsWithPods(device)).ToList();
        var others = devices.Except(airPods).ToList();

        foreach (var row in _otherRows.Where(row => others.All(device => device.Name != row.DeviceName)).ToList())
        {
            if (row == _draggedRow)
                EndDrag(drop: false);

            DevicesPanel.Children.Remove(row);
            _otherRows.Remove(row);
            _usbAdapterRows.Remove(row);
            row.Dispose();
        }
        UpdateTrayIcon();

        var added = others.Where(device => _otherRows.All(row => row.DeviceName != device.Name)).ToList();
        foreach (var device in added)
        {
            var name = device.Name;
            IAudioDeviceConnection connection = device.IsUsbAdapter
                ? new UsbHeadsetMonitor(name, _jabra)
                : new DeviceConnectionMonitor(name);
            // Windows stores only a level, so only Jabra's kit can say a headset is charging. A Jabra headset paired straight
            // with Windows, such as an Evolve2 75 without its adapter, takes both from the kit when it reports a level.
            Func<Task<BatteryReading?>> readBattery = device.IsUsbAdapter
                ? () => Task.FromResult(_jabra.FindByAdapter(name) is { } headset
                    ? new BatteryReading(headset.BatteryPercent, headset.IsCharging)
                    : null)
                : () => ReadPairedBatteryAsync(name);
            var row = new HeadphoneRow(name, TitleFor(device), () => PictureFor(device), ProductPictures.EarbudsForDeviceName(device.Name), _settings, connection, readBattery, _jabra);
            if (device.IsUsbAdapter)
                _usbAdapterRows.Add(row);

            row.LowBatteryAlert += (title, message) => LowBatteryAlert?.Invoke(title, message);
            row.DragStarted += () => StartDrag(row);
            row.ConnectionChanged += UpdateTrayIcon;
            row.SettingsResized += () => FitToRows(row);
            row.SettingsLayout = _settings.SettingsLayout;
            _otherRows.Add(row);
            DevicesPanel.Children.Add(row);
        }

        if (airPods.FirstOrDefault() is { } shown)
        {
            _airPodsName = shown.Name;
            ShowAirPodsPictures(AppleProducts.FamilyOf(shown.AppleProductId));
            Refresh();
        }

        _hasAirPods = airPods.Count > 0;
        ShowOnlyUnhidden();

        // A device paired again goes back to its saved place, and a new one goes last.
        if (added.Count > 0 && _draggedRow is null)
            ArrangeRows();

        ShowDividers();

        if (!_devicesShownOnce)
        {
            _devicesShownOnce = true;
            SizeToDevices();
            PositionWindow();
        }
    }

    private async Task<BatteryReading?> ReadPairedBatteryAsync(string name)
    {
        if (_jabra.FindDirect(name) is { BatteryPercent: not null } headset)
            return new BatteryReading(headset.BatteryPercent, headset.IsCharging);

        return new BatteryReading(await DeviceBatteryReader.ReadPercentAsync(name), false);
    }

    // A headset on a USB adapter is named after the headset once Jabra's kit reports it, and after the adapter until then.
    private string TitleFor(PairedAudioDevice device) =>
        device.IsUsbAdapter ? _jabra.HeadsetNameFor(device.Name) ?? device.Name : device.Name;

    // The picture matching the row's title, or the generic headphones placeholder when there's none. For a headset on a
    // USB adapter that's the headset's name once Jabra's kit reports it, as the adapter's name rarely says which headset.
    // AirPods Max follow the theme, and renamed ones are still recognized by their product ID.
    private ImageSource PictureFor(PairedAudioDevice device)
    {
        if (AppleProducts.FamilyOf(device.AppleProductId) == AirPodsFamily.AirPodsMax || PairedAudioDevices.IsAirPodsMax(device.Name))
            return ProductPictures.AirPodsMaxFor(device.AppleProductId, WindowBackdrop.IsLight);

        return ProductPictures.ForDeviceName(TitleFor(device)) ?? (ImageSource)FindResource("GenericHeadphonesImage");
    }

    private void ShowAirPodsPictures(AirPodsFamily family)
    {
        if (family == _airPodsFamily)
            return;

        _airPodsFamily = family;
        (RightPodPicture.Source, LeftPodPicture.Source, CasePicture.Source) = ProductPictures.ForAirPods(family);
    }

    // Puts the rows in the order the user dragged them into. Connecting or disconnecting never moves a row.
    private void ArrangeRows()
    {
        var rows = DeviceOrder.Sort(DevicesPanel.Children.Cast<UIElement>(), OrderKeyOf, _settings.DeviceOrder);

        DevicesPanel.Children.Clear();
        rows.ForEach(row => DevicesPanel.Children.Add(row));
        ShowDividers();
    }

    // Each moved row starts drawn where it was, then slides to its new place.
    // The places before include any slide still running, so a quick second drop starts from where the rows are seen.
    private void SlideIntoPlace(Dictionary<UIElement, double> before)
    {
        foreach (var row in before.Keys)
            row.RenderTransform = Transform.Identity;

        DevicesPanel.UpdateLayout();

        foreach (var (row, oldTop) in before)
        {
            var offset = oldTop - TopOf(row);
            if (Math.Abs(offset) < 0.5)
                continue;

            var slide = new TranslateTransform(0, offset);
            row.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, 0, ReorderDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            });
        }
    }

    private bool IsHidden(string orderKey) =>
        _settings.HiddenDevices.Contains(orderKey, StringComparer.OrdinalIgnoreCase);

    // Hidden devices keep their rows, collapsed, so they're still followed and come back as they were.
    // Only a message shows when there's nothing to list: one when nothing is paired, another when everything is hidden.
    private void ShowOnlyUnhidden()
    {
        AirPodsSection.Visibility = _hasAirPods && !IsHidden(AirPodsOrderKey) ? Visibility.Visible : Visibility.Collapsed;
        _otherRows.ForEach(row => row.Visibility = IsHidden(row.DeviceName) ? Visibility.Collapsed : Visibility.Visible);

        var anyPaired = _hasAirPods || _otherRows.Count > 0;
        NoDevicesPanel.Visibility = anyPaired ? Visibility.Collapsed : Visibility.Visible;
        AllHiddenPanel.Visibility = anyPaired && VisibleRows().Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowDividers();
    }

    private void EditListButton_Click(object sender, RoutedEventArgs e) => ShowListEditor(DeviceListArea.Visibility != Visibility.Visible);

    // The edit list takes the devices' place, and the pencil is filled with the accent color while it's open.
    // Closing it any way, with the pencil, the gear or hiding the window, applies and saves what was changed.
    private void ShowListEditor(bool open)
    {
        var wasOpen = DeviceListArea.Visibility == Visibility.Visible;

        if (open)
        {
            ShowAppSettings(false);
            EndDrag(drop: false);
            DeviceListView.Show(EntriesToEdit());
            DeviceListArea.ScrollToTop();
            EditListButton.SetResourceReference(BackgroundProperty, "AccentFillColorDefaultBrush");
            EditListButton.SetResourceReference(ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        }
        else
        {
            EditListButton.ClearValue(BackgroundProperty);
            EditListButton.ClearValue(ForegroundProperty);
        }

        DeviceListArea.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        DevicesView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;

        if (wasOpen && !open)
            ApplyListEdits();
    }

    // Every paired device, hidden ones too, in the order they're listed.
    private List<DeviceListEntry> EntriesToEdit() =>
        DevicesPanel.Children.Cast<UIElement>()
            .Where(row => row is HeadphoneRow || _hasAirPods)
            .Select(row => new DeviceListEntry(
                OrderKeyOf(row),
                row is HeadphoneRow headphones ? headphones.Title : _airPodsName ?? PairedAudioDevices.AirPodsName,
                !IsHidden(OrderKeyOf(row))))
            .ToList();

    // Devices that were unpaired while the list was open keep their saved place and stay hidden if they were.
    private void ApplyListEdits()
    {
        var entries = DeviceListView.Entries;
        var keys = entries.Select(entry => entry.Key).ToList();

        _settings.DeviceOrder = DeviceOrder.Merge(_settings.DeviceOrder, keys);
        _settings.HiddenDevices = _settings.HiddenDevices
            .Where(key => !keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            .Concat(entries.Where(entry => !entry.Shown).Select(entry => entry.Key))
            .ToList();
        _settings.Save();

        ShowOnlyUnhidden();
        ArrangeRows();
        SizeToDevices();
    }

    private double TopOf(UIElement row) => row.TranslatePoint(new Point(0, 0), DevicesPanel).Y;

    private static string OrderKeyOf(UIElement row) =>
        row is HeadphoneRow headphones ? headphones.DeviceName : AirPodsOrderKey;

    private List<UIElement> VisibleRows() =>
        DevicesPanel.Children.Cast<UIElement>().Where(row => row.Visibility == Visibility.Visible).ToList();

    // Lifts the row, and notes where every row sits in the list, as the drag works from those places.
    private void StartDrag(UIElement row)
    {
        foreach (var shown in VisibleRows())
            shown.RenderTransform = Transform.Identity;

        DevicesPanel.UpdateLayout();
        _dragRows = VisibleRows();
        _dragTops = _dragRows.Select(TopOf).ToList();
        _dragShifts.Clear();
        _draggedRow = row;
        _draggedIndex = _dropIndex = _dragRows.IndexOf(row);
        _dragStartY = Mouse.GetPosition(DevicesPanel).Y;
        _draggedSlide = new TranslateTransform();
        row.RenderTransform = _draggedSlide;
        Lift(row, true);
        DevicesArea.CaptureMouse();
    }

    // The dragged row follows the mouse, and the rows it passes slide aside to open a gap where it would land.
    private void MoveDrag(Point mouse)
    {
        if (_draggedRow is not { } row)
            return;

        var top = _dragTops[_draggedIndex];
        var height = row.RenderSize.Height;
        var lastBottom = _dragTops[^1] + _dragRows[^1].RenderSize.Height;
        var offset = Math.Clamp(mouse.Y - _dragStartY, -top, lastBottom - height - top);
        _draggedSlide.Y = offset;

        // A row is passed once the dragged row's leading edge crosses its middle: the top edge going up, the bottom edge going down.
        // Edges rather than the dragged row's middle, because the row can't leave the list, and a tall row's middle
        // would never get past a shorter first or last row.
        var draggedTop = top + offset;
        var draggedBottom = draggedTop + height;
        _dropIndex = _draggedIndex;

        for (var index = 0; index < _dragRows.Count; index++)
        {
            if (index == _draggedIndex)
                continue;

            var middle = _dragTops[index] + _dragRows[index].RenderSize.Height / 2;
            var passed = index < _draggedIndex ? draggedTop < middle : draggedBottom > middle;
            if (passed)
                _dropIndex += index < _draggedIndex ? -1 : 1;

            ShiftRow(_dragRows[index], !passed ? 0 : index < _draggedIndex ? height : -height);
        }
    }

    // Slides a row aside, starting a new slide only when where it should be changes.
    private void ShiftRow(UIElement row, double shift)
    {
        if (_dragShifts.TryGetValue(row, out var current) && current == shift)
            return;

        _dragShifts[row] = shift;
        if (row.RenderTransform is not TranslateTransform slide || slide.IsFrozen)
        {
            slide = new TranslateTransform();
            row.RenderTransform = slide;
        }

        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(shift, ShiftDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    // On a drop the row moves to its new place in the list; either way, every row slides from where it's seen to where it belongs.
    private void EndDrag(bool drop)
    {
        if (_draggedRow is not { } row)
            return;

        // Cleared first, because releasing the mouse comes back here through LostMouseCapture.
        _draggedRow = null;
        DevicesArea.ReleaseMouseCapture();

        var before = VisibleRows().ToDictionary(shown => shown, TopOf);
        Lift(row, false);

        var moved = drop && _dropIndex != _draggedIndex;
        if (moved)
        {
            var others = _dragRows.Where(other => other != row).ToList();
            var target = _dropIndex < others.Count ? others[_dropIndex] : null;
            DevicesPanel.Children.Remove(row);
            DevicesPanel.Children.Insert(target is null ? DevicesPanel.Children.Count : DevicesPanel.Children.IndexOf(target), row);
            ShowDividers();
        }

        SlideIntoPlace(before);

        if (moved)
        {
            _settings.DeviceOrder = DeviceOrder.Merge(_settings.DeviceOrder, VisibleRows().Select(OrderKeyOf).ToList());
            _settings.Save();
        }
    }

    private void Lift(UIElement row, bool lifted)
    {
        if (row is HeadphoneRow headphones)
            headphones.Lifted = lifted;
        else
        {
            LiftedCard.Apply(AirPodsSection, lifted);
            AirPodsDivider.Opacity = lifted ? 0 : 1;
        }
    }

    private void ShowDividers()
    {
        var isFirst = true;

        foreach (UIElement row in DevicesPanel.Children)
        {
            if (row.Visibility != Visibility.Visible)
                continue;

            if (row is HeadphoneRow headphones)
                headphones.ShowDivider = !isFirst;
            else
                AirPodsDivider.Visibility = isFirst ? Visibility.Hidden : Visibility.Visible;

            isFirst = false;
        }
    }

    private void SizeToDevices()
    {
        // The window keeps its size and place while the list is being edited, and fits the devices once editing ends.
        if (DeviceListArea.Visibility == Visibility.Visible)
            return;

        var wasInCorner = IsInCorner();
        var bottom = Top + Height;
        double defaultHeight;

        if (NoDevicesPanel.Visibility == Visibility.Visible || AllHiddenPanel.Visibility == Visibility.Visible)
            _smallestHeight = _allDevicesHeight = defaultHeight = NoDevicesHeight + UpdateBarHeight;
        else
        {
            MeasureDevices();

            var rows = VisibleRows();
            _smallestHeight = HeightOfRows(rows, 1);
            _allDevicesHeight = HeightOfRows(rows, rows.Count);
            defaultHeight = HeightOfRows(rows, DefaultVisibleRows);
        }

        ResizeTo(_settings.WindowHeight ?? defaultHeight);
        KeepPlace(wasInCorner, bottom);
    }

    // A row's settings can be taller than its pictures, so the list scrolls to fit them instead of the window growing,
    // and shrinks back once they close. A row whose settings open is scrolled into view, so they can be seen.
    // With settings always shown, a window that fitted every device grows to keep fitting them, so one pair of headphones
    // never needs scrolling, and nothing is scrolled to, as the settings open by themselves.
    private void FitToRows(UIElement row)
    {
        if (!_devicesShownOnce || DeviceListArea.Visibility == Visibility.Visible)
            return;

        var wasInCorner = IsInCorner();
        var bottom = Top + Height;

        MeasureDevices();
        var fittedAll = Height >= _allDevicesHeight - 1;
        var rows = VisibleRows();
        _allDevicesHeight = HeightOfRows(rows, rows.Count);
        ResizeTo(fittedAll && SettingsAlwaysShown ? _allDevicesHeight : Height);
        KeepPlace(wasInCorner, bottom);

        // Waits for the new layout, so the row is scrolled to where it ends up.
        if (row is HeadphoneRow { SettingsOpen: true } openRow && !SettingsAlwaysShown)
            Dispatcher.BeginInvoke(() => openRow.BringIntoView(), DispatcherPriority.Loaded);
    }

    // Measuring alone gives back the last size when only something inside a row changed, as WPF passes that on to the row and
    // the list only when it next lays out the window. So that layout runs first.
    private void MeasureDevices()
    {
        DevicesPanel.UpdateLayout();
        DevicesPanel.Measure(new Size(Width - WindowEdges, double.PositiveInfinity));
    }

    // The window height that shows this many of the rows, measured beforehand.
    private double HeightOfRows(List<UIElement> rows, int count) =>
        Math.Ceiling(
            rows.Take(count).Sum(row => row.DesiredSize.Height)
            + DevicesPanel.Margin.Top + DevicesPanel.Margin.Bottom + TitleBarHeight + UpdateBarHeight + WindowEdges);

    // Whether the window sits where it opens by default: in the bottom-right corner, above the taskbar.
    private bool IsInCorner()
    {
        var workArea = SystemParameters.WorkArea;
        return Math.Abs(Left - (workArea.Right - Width - CornerGap)) < 1
            && Math.Abs(Top + Height - (workArea.Bottom - CornerGap)) < 1;
    }

    // Once the window has a place: in its corner it grows and shrinks upwards, keeping its bottom edge against the taskbar,
    // as when its top edge is dragged. Anywhere else it keeps its top edge where it was put, and grows and shrinks downwards.
    // Either way it stays on screen, and the new place is saved, so a remembered position reopens the same way.
    private void KeepPlace(bool inCorner, double bottom)
    {
        if (!_placed)
            return;

        var screensBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        var top = inCorner ? bottom - Height : Math.Min(Top, screensBottom - Height);
        top = Math.Max(SystemParameters.VirtualScreenTop, top);
        if (Math.Abs(top - Top) < 0.5)
            return;

        Top = top;
        SavePosition();
    }

    private void ResizeTo(double height)
    {
        var screenLimit = SystemParameters.WorkArea.Height - 2 * CornerGap;
        var largest = Math.Max(_smallestHeight, Math.Min(_allDevicesHeight, screenLimit));

        Height = Math.Clamp(height, _smallestHeight, largest);

        // Only shown when something doesn't fit, which the user can choose by making the window smaller.
        DevicesScroller.VerticalScrollBarVisibility = Height < _allDevicesHeight
            ? ScrollBarVisibility.Visible
            : ScrollBarVisibility.Disabled;
    }

    private void TopEdge_DragDelta(object sender, DragDeltaEventArgs e)
    {
        // Keeps the bottom edge where it is, as the window sits on the taskbar.
        var bottom = Top + Height;
        ResizeTo(Height - e.VerticalChange);
        Top = bottom - Height;
    }

    private void BottomEdge_DragDelta(object sender, DragDeltaEventArgs e) => ResizeTo(Height + e.VerticalChange);

    // Dragging the top edge moves the window's top too, so its position is saved with its height.
    private void ResizeEdge_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _settings.WindowHeight = Height;
        SavePosition();
    }

    private void ToggleSettings() => ShowSettings(SettingsPanel.Visibility != Visibility.Visible);

    // With settings always shown, the pictures and volume stay, so the AirPods row can change height.
    private void ShowSettings(bool open)
    {
        var always = SettingsAlwaysShown;
        var replacesPictures = open && !always;
        var wasOpen = SettingsPanel.Visibility == Visibility.Visible;
        SettingsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        AirPodsParts.Visibility = replacesPictures ? Visibility.Collapsed : Visibility.Visible;
        AirPodsVolume.Visibility = replacesPictures ? Visibility.Collapsed : Visibility.Visible;
        AirPodsHeader.SettingsOpen = replacesPictures;
        if (always && open != wasOpen)
            FitToRows(AirPodsSection);
    }

    private bool SettingsAlwaysShown => _settings.SettingsLayout != DeviceSettingsLayout.BehindButton;

    private void OnSettingsLayoutChanged()
    {
        _layoutNeedsRoom = true;
        ApplySettingsLayout();
    }

    // Puts every device's settings beside its pictures, under its volume or in place of both, and opens or closes them to match.
    private void ApplySettingsLayout()
    {
        AirPodsHeader.ShowSettings = !SettingsAlwaysShown;
        ShowAirPodsCompact(_settings.SettingsLayout == DeviceSettingsLayout.Beside);
        PlaceAirPodsSettings();
        ShowSettings(SettingsAlwaysShown && AirPodsHeader.State != DeviceConnectionState.NotPaired);
        _otherRows.ForEach(row => row.SettingsLayout = _settings.SettingsLayout);

        // The AirPods row changes height when its settings move, even if they stay closed.
        FitToRows(AirPodsSection);
    }

    // Smaller pods, and the case as a battery level under them instead of a picture, which leaves room for the settings beside them.
    private void ShowAirPodsCompact(bool compact)
    {
        AirPodsHeader.Compact = compact;
        AirPodsLowBattery.Compact = compact;
        EarDetectionTitle.FontSize = compact ? 13 : 14;
        EarDetectionText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        LeftPodPicture.Height = RightPodPicture.Height = compact ? 72 : 96;
        CasePicture.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CaseColumn.Width = new GridLength(compact ? 0 : 130);
        Grid.SetColumn(CaseArea, compact ? 0 : 3);
        Grid.SetColumnSpan(CaseArea, compact ? 2 : 1);
        Grid.SetRow(CaseArea, compact ? 1 : 0);
        CaseArea.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);

        // As wide as both pods' badges together.
        CaseBattery.BadgeWidth = compact ? 160 : 72;
        CaseBattery.Label = compact ? "Case" : null;

        // With no picture of the case, its badge stays in place of it, as the case only reports while a pod is in it.
        CaseBattery.AlwaysShowsLabel = compact;
        AirPodsParts.Height = compact ? double.NaN : 130;
        Grid.SetColumnSpan(AirPodsParts, compact ? 1 : 2);

        // The case's level is written again with its new label.
        Refresh();
    }

    private void PlaceAirPodsSettings()
    {
        ((Panel)SettingsPanel.Parent).Children.Remove(SettingsPanel);
        switch (_settings.SettingsLayout)
        {
            case DeviceSettingsLayout.Beside:
                AirPodsPictureRow.Children.Add(SettingsPanel);
                Grid.SetColumn(SettingsPanel, 1);
                SettingsPanel.Margin = new Thickness(20, 0, 0, 0);
                break;
            case DeviceSettingsLayout.Below:
                AirPodsLayout.Children.Add(SettingsPanel);
                SettingsPanel.Margin = new Thickness(22, 12, 0, 0);
                break;
            default:
                AirPodsLayout.Children.Insert(AirPodsLayout.Children.IndexOf(AirPodsVolume), SettingsPanel);
                SettingsPanel.Margin = new Thickness(22, 0, 0, 0);
                break;
        }

        SettingsPanel.Height = SettingsAlwaysShown ? double.NaN : 172;
    }

    // Covered by the Settings page, the devices can't be measured, so this waits until they show.
    private void SizeToNewLayout()
    {
        if (!_layoutNeedsRoom || !IsVisible || DevicesView.Visibility != Visibility.Visible)
            return;

        _layoutNeedsRoom = false;
        SizeToDevices();
    }

    // Reads the headsets' settings again as the window shows, as their own buttons can change them meanwhile.
    private void ShowAlwaysShownSettings()
    {
        if (SettingsAlwaysShown && AirPodsHeader.State != DeviceConnectionState.NotPaired)
            ShowSettings(true);

        _otherRows.ForEach(row => row.ShowAlwaysShownSettings());
    }

    private void EarDetectionToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.EarDetectionEnabled = EarDetectionToggle.IsChecked == true;
        _settings.Save();
        _earDetector.Reset();
        _pausedApps = [];
        ShowEarDetectionSetting();
        UpdateScanning();
    }

    private void ShowEarDetectionSetting()
    {
        EarDetectionToggle.IsChecked = _settings.EarDetectionEnabled;
        EarDetectionText.Text = _settings.EarDetectionEnabled ? "On" : "Off";
    }

    private void OnAirPodsLowBatteryChanged(bool enabled, int level)
    {
        _settings.LowBatteryEnabled = enabled;
        _settings.LowBatteryLevel = level;
        _settings.Save();
        _lowBatteryWatcher.Reset();
    }

    private void ApplyLowBatteryAlerts(AirPodsStatus status)
    {
        if (!_settings.LowBatteryEnabled || AirPodsHeader.State != DeviceConnectionState.Connected)
            return;

        var alerts = _lowBatteryWatcher.Update(status, _settings.LowBatteryLevel);
        if (alerts.Count > 0)
            LowBatteryAlert?.Invoke("AirPods battery low", string.Join(Environment.NewLine, alerts));
    }

    private void ApplyEarDetection(AirPodsStatus status)
    {
        _lastInEar = (status.LeftInEar, status.RightInEar);
        RunEarDetectionAsync().Forget();
    }

    // Also runs on a timer, because the next broadcast can be seconds away and a change shouldn't wait for it.
    private async Task RunEarDetectionAsync()
    {
        if (_lastInEar is not { } inEar
            || !_settings.EarDetectionEnabled
            || AirPodsHeader.State != DeviceConnectionState.Connected)
            return;

        var action = _earDetector.Update(inEar.Left, inEar.Right, DateTimeOffset.Now);
        if (action == EarAction.None)
            return;

        // One at a time, because a pod can go back in while the pause is still running.
        await _earActionGate.WaitAsync();
        try
        {
            if (action == EarAction.Pause)
            {
                // Sound coming from the speakers shouldn't stop because a pod came out.
                if (await _airPodsConnection.IsDefaultOutputAsync())
                    _pausedApps = _pausedApps.Union(await MediaSession.PauseAllPlayingAsync()).ToList();
            }
            else
            {
                // Only what this app paused is resumed, so anything the user paused stays paused.
                var apps = _pausedApps;
                _pausedApps = [];
                await MediaSession.PlayAsync(apps);
            }
        }
        catch (Exception)
        {
            // A media app refusing the command shouldn't affect anything else.
        }
        finally
        {
            _earActionGate.Release();
        }
    }

    // DragMove returns once the mouse is let go, so the window has reached its new place.
    private void CaptionBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        DragMove();
        SavePosition();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();

    private void UpdateButton_Click(object sender, RoutedEventArgs e) => UpdateClicked?.Invoke();

    // Dismisses the version, not just the bar: the updater deletes its files and doesn't offer it again until a newer one comes out or someone checks.
    private void DismissUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_readyUpdateVersion is { } version)
            UpdateDismissed?.Invoke(version);

        _readyUpdateVersion = null;
        AppSettingsView.ShowUpdateDismissed();
        ShowUpdateBar();
        if (IsVisible)
            SizeToDevices();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowAppSettings(AppSettingsArea.Visibility != Visibility.Visible);

    private void ReleaseNotesButton_Click(object sender, RoutedEventArgs e) => ShowReleaseNotesAsync().Forget();

    private async Task ShowReleaseNotesAsync()
    {
        if (_updater is null || !_updater.IsInstalled)
            return;

        ShowAppSettings(false);
        ShowListEditor(false);
        DevicesView.Visibility = Visibility.Collapsed;
        ReleaseNotesArea.Visibility = Visibility.Visible;
        ReleaseNotesVersion.Text = "Loading...";
        ReleaseNotesText.Text = "";
        ReleaseNotesButton.IsEnabled = false;

        try
        {
            if (await _updater.LatestReleaseNotesAsync() is { } release)
            {
                ReleaseNotesVersion.Text = $"Version {release.Version}";
                ReleaseNotesText.Text = string.IsNullOrWhiteSpace(release.Notes)
                    ? "No release notes are available for this version."
                    : release.Notes;
            }
            else
            {
                ReleaseNotesVersion.Text = "";
                ReleaseNotesText.Text = "Couldn't load release notes. Try again later.";
            }
        }
        finally
        {
            ReleaseNotesButton.IsEnabled = true;
        }

        ReleaseNotesArea.ScrollToTop();
    }

    private void ReleaseNotesBackButton_Click(object sender, RoutedEventArgs e)
    {
        ReleaseNotesArea.Visibility = Visibility.Collapsed;
        DevicesView.Visibility = Visibility.Visible;
        DevicesScroller.ScrollToTop();
    }

    // The app's settings take the devices' place, and the gear is filled with the accent color while they're open.
    private void ShowAppSettings(bool open)
    {
        ReleaseNotesArea.Visibility = Visibility.Collapsed;
        if (open)
        {
            ShowListEditor(false);
            AppSettingsView.Show(_settings);
            AppSettingsArea.ScrollToTop();
            SettingsButton.SetResourceReference(BackgroundProperty, "AccentFillColorDefaultBrush");
            SettingsButton.SetResourceReference(ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        }
        else
        {
            SettingsButton.ClearValue(BackgroundProperty);
            SettingsButton.ClearValue(ForegroundProperty);
        }

        AppSettingsArea.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        DevicesView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;

        // Hidden for settings without resizing, so the window is the same height when they close.
        ShowUpdateBar();
        if (!open && _updateBarNeedsRoom)
        {
            _updateBarNeedsRoom = false;
            if (IsVisible)
                SizeToDevices();
        }

        SizeToNewLayout();
    }

    // The bar shows on the device list only: in Settings, the Updates row offers the same.
    private void ShowUpdateBar() =>
        UpdateBar.Visibility = _readyUpdateVersion is not null && AppSettingsArea.Visibility != Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

    // Where it was last dragged to, if that's remembered and its title bar is still on a screen, or else the
    // bottom-right corner above the taskbar. It may be taller than when it was saved, so its bottom is kept on screen.
    private void PositionWindow()
    {
        _placed = true;

        if (_settings is { RememberPosition: true, WindowLeft: { } left, WindowTop: { } top } && IsTitleBarOnScreen(left, top))
        {
            var screensBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
            Left = left;
            Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(top, screensBottom - Height));
            return;
        }

        PositionInCorner();
    }

    // The middle of the title bar, which is what moves the window, so a window found there can always be dragged back.
    private bool IsTitleBarOnScreen(double left, double top)
    {
        var x = left + Width / 2;
        var y = top + TitleBarHeight / 2;
        return x >= SystemParameters.VirtualScreenLeft
            && x <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && y >= SystemParameters.VirtualScreenTop
            && y <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
    }

    private void PositionInCorner()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - CornerGap;
        Top = workArea.Bottom - Height - CornerGap;
    }

    // Saved whether or not it's remembered, so turning Remember app position on keeps the window where it is.
    private void SavePosition()
    {
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.Save();
    }

    // Either way the window stays where it is now. Turned on, that's saved. Turned off, the window opens in the corner
    // again the next time it's shown.
    private void OnRememberPositionChanged(bool on)
    {
        if (on)
            SavePosition();
    }

    private void OnClickedAway()
    {
        if (!_closeAllowed)
        {
            _lastHiddenByClickAway = DateTimeOffset.Now;
            Hide();
        }
    }

    private void WatchPairings()
    {
        try
        {
            _pairedWatcher = new PairedDeviceWatcher();
            _pairedWatcher.Changed += () => Dispatcher.BeginInvoke(() => OnDevicesMayHaveChanged());
        }
        catch (Exception)
        {
            // The list is still read again each time the window opens.
        }
    }

    // Waits for the events to settle, starting the wait again with each one.
    private void OnDevicesMayHaveChanged()
    {
        _deviceChangeTimer.Stop();
        _deviceChangeTimer.Start();
    }

    private void WatchOutput()
    {
        try
        {
            _outputWatcher = new DefaultOutputWatcher();
            _outputWatcher.Changed += () => Dispatcher.BeginInvoke(() =>
            {
                AirPodsHeader.RefreshOutputStateAsync().Forget();
                AirPodsVolume.Refresh();
                _otherRows.ForEach(row => row.RefreshOutputState());
                OnDevicesMayHaveChanged();
            });
        }
        catch (Exception)
        {
            // The rows still recheck the output every few seconds without this.
        }
    }

    private async Task StartJabraAsync()
    {
        _jabra.Changed += () => Dispatcher.BeginInvoke(() => OnJabraChanged());

        try
        {
            // Without a partner key the kit may refuse to start, and Jabra rows then show no battery.
            await _jabra.StartAsync(_settings.JabraPartnerKey ?? "");
            AppLog.Write($"Jabra's kit started, {(string.IsNullOrWhiteSpace(_settings.JabraPartnerKey) ? "without" : "with")} a partner key.");
        }
        catch (Exception exception)
        {
            // The Jabra row still works without the battery level.
            AppLog.Write($"Jabra's kit didn't start: {exception.Message}");
        }
    }

    private void OnJabraChanged()
    {
        foreach (var row in _usbAdapterRows)
        {
            row.Title = _jabra.HeadsetNameFor(row.DeviceName) ?? row.DeviceName;
            row.RefreshConnection();
            row.RefreshBatteryAsync().Forget();
        }
    }

    private void OnAirPodsStateChanged(DeviceConnectionState state)
    {
        // Ear detection and the low battery notification are the app's own, so the settings stay open while the AirPods
        // are off. They only close once the AirPods are no longer paired.
        if (state == DeviceConnectionState.NotPaired)
            ShowSettings(false);
        else if (SettingsAlwaysShown)
            ShowSettings(true);

        if (state == DeviceConnectionState.Disconnected)
        {
            _tracker.Clear();
            _earDetector.Reset();
            _lastInEar = null;
            _pausedApps = [];
        }

        AirPodsVolume.Refresh();
        Refresh();
        UpdateScanning();
        UpdateTrayIcon();
    }

    private void UpdateTrayIcon()
    {
        var anyConnected = AirPodsHeader.State == DeviceConnectionState.Connected || _otherRows.Any(row => row.IsConnected);
        var blue = _settings.BlueIconWhenConnected && anyConnected;
        LogConnections(blue);
        if (blue == _trayIconBlue)
            return;

        _trayIconBlue = blue;
        TitleLogo.ShowBlue(blue);
        TrayIconBlueChanged?.Invoke(blue);
    }

    // Written only when something changes, to tell why the tray icon is the color it is.
    private void LogConnections(bool blue)
    {
        var devices = _otherRows.Select(row => $"{row.DeviceName} {(row.IsConnected ? "connected" : "not connected")}");
        if (_hasAirPods)
            devices = devices.Prepend($"AirPods {(AirPodsHeader.State == DeviceConnectionState.Connected ? "connected" : "not connected")}");

        var setting = _settings.BlueIconWhenConnected ? "on" : "off";
        var jabra = _jabra.DeviceNames is { Count: > 0 } names ? string.Join(", ", names) : "nothing";
        var connections = $"Tray icon {(blue ? "blue" : "white")}, with Blue icon when connected {setting}: "
            + $"{string.Join(", ", devices)}. Jabra's kit sees {jabra}.";
        if (connections == _loggedConnections)
            return;

        _loggedConnections = connections;
        AppLog.Write(connections);
    }

    private void StartScanning()
    {
        SetScanError(null);

        try
        {
            _monitor.Start();
            _scanning = true;
        }
        catch (Exception ex)
        {
            OnScanFailed($"Couldn't start Bluetooth scanning: {ex.Message}");
        }
    }

    private void StopScanning()
    {
        _monitor.Stop();
        _scanning = false;
    }

    // Listens all the time while the window shows the batteries or ear detection needs every change, and otherwise only
    // during the checks made while hidden. A check under way is left to end by itself.
    private void UpdateScanning()
    {
        if (NeedsScanning)
        {
            _scanStopTimer.Stop();
            if (!_scanning)
                StartScanning();
        }
        else if (_scanning && !_scanStopTimer.IsEnabled)
            StopScanning();
    }

    private void CheckWhileHidden()
    {
        if (_scanning)
            return;

        StartScanning();
        _scanStopTimer.Start();
    }

    private void OnHiddenScanEnded()
    {
        _scanStopTimer.Stop();
        if (!NeedsScanning)
            StopScanning();
    }

    private void OnStatusReceived(AirPodsStatus status)
    {
        SetScanError(null);
        if (CanShowBattery)
        {
            _tracker.Update(status, DateTimeOffset.Now);
            ApplyEarDetection(status);
            ApplyLowBatteryAlerts(status);
        }

        // Nobody sees the batteries while the window is hidden, and they're shown again as it opens.
        if (IsVisible)
            Refresh();
    }

    private void OnScanFailed(string message)
    {
        _scanning = false;
        SetScanError(message);
    }

    private void SetScanError(string? message) => AirPodsHeader.Notice = message;

    private void Refresh()
    {
        var now = DateTimeOffset.Now;
        var snapshot = CanShowBattery ? _tracker.Current : null;

        AirPodsHeader.Title = _airPodsName ?? PairedAudioDevices.AirPodsName;

        if (snapshot is not null)
        {
            RightBattery.Show(snapshot.Right, now);
            LeftBattery.Show(snapshot.Left, now);
            CaseBattery.Show(snapshot.Case, now);
        }
        else
        {
            RightBattery.Clear();
            LeftBattery.Clear();
            CaseBattery.Clear();
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
