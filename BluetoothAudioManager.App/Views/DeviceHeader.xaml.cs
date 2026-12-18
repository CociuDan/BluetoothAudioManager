using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Interfaces;
using BluetoothAudioManager.Shared.Extensions;

namespace BluetoothAudioManager.App.Views;

/// <summary>A device's title, connection buttons and messages.</summary>
public partial class DeviceHeader : UserControl
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(15);

    // How long a failure stays under the title before it clears by itself.
    private static readonly TimeSpan FailureShownFor = TimeSpan.FromSeconds(6);

    private readonly DispatcherTimer _findTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _failureTimer = new() { Interval = FailureShownFor };
    private IAudioDeviceConnection? _connection;
    private bool _findingDevices;
    private string? _busyMessage;
    private string? _failureMessage;
    private string? _notice;
    private bool _isDefaultOutput;
    private bool _hasOutput;

    public DeviceHeader()
    {
        InitializeComponent();
        _findTimer.Tick += (_, _) => OnFindTimerTick();
        _failureTimer.Tick += (_, _) => ShowFailure(null);
    }

    public event Action<DeviceConnectionState>? StateChanged;

    public event Action? SettingsClicked;

    /// <summary>Raised when the user presses on the drag handle, to start dragging the device to another place.</summary>
    public event Action? DragStarted;

    public bool SettingsOpen
    {
        set => SetHighlight(SettingsButton, value);
    }

    public DeviceConnectionState? State { get; private set; }

    public string Title
    {
        set
        {
            TitleText.Text = value;
            TitleText.ToolTip = value;
        }
    }

    public bool ShowSettings
    {
        set => SettingsButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Whether messages take a smaller line under the title. Its space stays either way, so nothing moves when one shows.</summary>
    public bool Compact
    {
        set
        {
            MessageText.Height = value ? 16 : 20;
            MessageText.Margin = value ? new Thickness(22, 0, 0, 0) : new Thickness(22, 4, 0, 12);
            if (value)
                MessageText.FontSize = 12;
            else
                MessageText.ClearValue(TextBlock.FontSizeProperty);
        }
    }

    /// <summary>A message from the owner, shown when nothing more urgent is.</summary>
    public string? Notice
    {
        set
        {
            _notice = value;
            UpdateDisplay();
        }
    }

    public void Follow(IAudioDeviceConnection connection)
    {
        _connection = connection;
        connection.StateChanged += state => Dispatcher.BeginInvoke(() => OnStateChanged(state));
        FindDevicesAsync().Forget();
        _findTimer.Start();
    }

    public void Stop()
    {
        _findTimer.Stop();
        _failureTimer.Stop();
    }

    /// <summary>Checks the connection now, rather than waiting for the next regular check.</summary>
    public void CheckNow()
    {
        if (!_findingDevices && _busyMessage is null && _connection is not null)
            FindDevicesAsync().Forget();
    }

    public async Task RefreshOutputStateAsync()
    {
        if (_connection is null)
            return;

        try
        {
            var connected = State == DeviceConnectionState.Connected;
            _hasOutput = connected && await _connection.HasOutputAsync();
            _isDefaultOutput = _hasOutput && await _connection.IsDefaultOutputAsync();
        }
        catch (Exception)
        {
            _hasOutput = false;
            _isDefaultOutput = false;
        }

        UpdateDisplay();
    }

    private void OnFindTimerTick()
    {
        if (!_findingDevices && _busyMessage is null && _connection is not null)
            FindDevicesAsync().Forget();

        RefreshOutputStateAsync().Forget();
    }

    private async Task FindDevicesAsync()
    {
        _findingDevices = true;

        try
        {
            await _connection!.FindDevicesAsync();
        }
        catch (Exception)
        {
            OnStateChanged(DeviceConnectionState.NotPaired);
        }
        finally
        {
            _findingDevices = false;
        }
    }

    private void OnStateChanged(DeviceConnectionState state)
    {
        if (state != State && _busyMessage is null)
            ShowFailure(null);

        State = state;
        UpdateDisplay();
        RefreshOutputStateAsync().Forget();
        StateChanged?.Invoke(state);
    }

    private void OutputButton_Click(object sender, RoutedEventArgs e) => UseAsOutputAsync().Forget();

    private async Task UseAsOutputAsync()
    {
        if (_isDefaultOutput)
            return;

        // Highlighted straight away, because the switch itself takes a moment.
        _isDefaultOutput = true;
        UpdateDisplay();

        bool switched;
        try
        {
            switched = await _connection!.SetAsDefaultOutputAsync();
        }
        catch (Exception)
        {
            switched = false;
        }

        ShowFailure(switched ? null : "Couldn't switch the system output");
        RefreshOutputStateAsync().Forget();
    }

    // A failure clears itself after a while, or sooner when something else replaces it.
    private void ShowFailure(string? message)
    {
        _failureMessage = message;
        _failureTimer.Stop();
        if (message is not null)
            _failureTimer.Start();

        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        var connected = State == DeviceConnectionState.Connected;
        var paired = connected || State == DeviceConnectionState.Disconnected;

        // Checked every time, because for a headset on a USB adapter it only becomes known once Jabra's kit finds the adapter.
        var canConnect = _connection?.CanConnect != false;
        ConnectButton.Visibility = canConnect ? Visibility.Visible : Visibility.Collapsed;
        ReconnectButton.Visibility = canConnect ? Visibility.Visible : Visibility.Collapsed;
        OutputButton.Margin = new Thickness(0, 0, canConnect ? 8 : 0, 0);

        // Only once Windows has the sound output ready, which comes a moment after the Bluetooth connection.
        OutputButton.IsEnabled = _busyMessage is null && connected && _hasOutput;
        ShowOutputHighlight(_isDefaultOutput && connected);
        ConnectButton.Content = connected ? "Disconnect" : "Connect";
        ConnectButton.IsEnabled = _busyMessage is null && paired;
        ReconnectButton.IsEnabled = _busyMessage is null && connected;
        // The app's own settings, such as the low battery notification, can be changed while the device is off.
        SettingsButton.IsEnabled = paired;
        MessageText.Text = _busyMessage
            ?? _failureMessage
            ?? _notice
            ?? (State == DeviceConnectionState.NotPaired ? "Not found in Windows' paired devices" : "");
    }

    private void ShowOutputHighlight(bool isOutput)
    {
        var description = isOutput ? "Current system output" : "Use as system output";
        OutputButton.ToolTip = description;
        AutomationProperties.SetName(OutputButton, description);
        SetHighlight(OutputButton, isOutput);
    }

    private static void SetHighlight(Button button, bool highlighted)
    {
        if (highlighted)
        {
            button.SetResourceReference(BackgroundProperty, "AccentFillColorDefaultBrush");
            button.SetResourceReference(ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        }
        else
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SettingsClicked?.Invoke();

    // The full name shows on hover only when the buttons leave too little room and it's cut short.
    private void TitleText_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        var fullWidth = new FormattedText(
            TitleText.Text,
            CultureInfo.CurrentCulture,
            TitleText.FlowDirection,
            new Typeface(TitleText.FontFamily, TitleText.FontStyle, TitleText.FontWeight, TitleText.FontStretch),
            TitleText.FontSize,
            TitleText.Foreground,
            VisualTreeHelper.GetDpi(TitleText).PixelsPerDip).WidthIncludingTrailingWhitespace;

        if (fullWidth <= TitleText.ActualWidth + 0.5)
            e.Handled = true;
    }

    // The dots show while the mouse is over the name or the handle itself.
    private void Handle_MouseChanged(object sender, MouseEventArgs e) =>
        DragDots.Opacity = TitleText.IsMouseOver || DragHandle.IsMouseOver ? 1 : 0;

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        DragStarted?.Invoke();
    }

    private void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        var action = State == DeviceConnectionState.Connected
            ? RunActionAsync("Disconnecting", "Disconnect failed", _connection!.DisconnectAsync)
            : RunActionAsync("Connecting", "Connection failed", _connection!.ConnectAsync);
        action.Forget();
    }

    private void ReconnectButton_Click(object sender, RoutedEventArgs e) =>
        RunActionAsync("Reconnecting", "Reconnect failed", _connection!.ReconnectAsync).Forget();

    private async Task RunActionAsync(string busyMessage, string failureMessage, Func<TimeSpan, Task<DeviceActionResult>> action)
    {
        _busyMessage = busyMessage;
        ShowFailure(null);

        DeviceActionResult result;
        try
        {
            result = await action(ActionTimeout);
        }
        catch (Exception)
        {
            result = DeviceActionResult.TimedOut;
        }

        _busyMessage = null;
        ShowFailure(result switch
        {
            DeviceActionResult.Succeeded => null,
            DeviceActionResult.NoAudioOutput => $"{failureMessage}: pair the device in Windows again",
            _ => failureMessage,
        });
    }
}
