using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BluetoothAudioManager.App.Interop;
using BluetoothAudioManager.Shared.Extensions;

namespace BluetoothAudioManager.App.Services;

/// <summary>
/// The app's icon in the system tray, with its right-click menu. It talks to Windows directly rather than through Windows
/// Forms, which the app would otherwise load just for this.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const string Tip = "Bluetooth Audio Manager";
    private const uint IconId = 1;

    // The message Windows sends the hidden window when something happens to the icon: WM_APP + 1.
    private const int CallbackMessage = 0x8001;

    private const int WmNull = 0x0000;
    private const int WmContextMenu = 0x007B;
    private const int WmLeftButtonUp = 0x0202;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const uint NifMessage = 0x01;
    private const uint NifIcon = 0x02;
    private const uint NifTip = 0x04;
    private const uint NifInfo = 0x10;
    private const uint NifShowTip = 0x80;
    private const uint NiifInfo = 1;
    private const uint NiifWarning = 2;

    // Version 4 sends WM_CONTEXTMENU, for the mouse and the keyboard alike, with where to open the menu.
    private const uint NotifyIconVersion4 = 4;

    private const uint MenuString = 0x0000;
    private const uint MenuGrayed = 0x0001;
    private const uint MenuChecked = 0x0008;
    private const uint MenuSeparator = 0x0800;
    private const uint TrackRightButton = 0x0002;
    private const uint TrackReturnCommand = 0x0100;

    private const int UpdateCommand = 1;
    private const int StartWithSystemCommand = 2;
    private const int CheckCommand = 3;
    private const int ExitCommand = 4;

    private const int SmallIconWidth = 49;
    private const uint IconFormatVersion = 0x00030000;

    private static readonly Uri IconUri = new("pack://application:,,,/Assets/TrayIcon.ico");

    /// <summary>Bluetooth's own blue, for the symbol while headphones are connected. The title bar's logo uses it too.</summary>
    public static readonly Color ConnectedBlue = Color.FromRgb(0x00, 0x82, 0xFC);

    // The speaker's gray, as in TrayIcon.svg.
    private static readonly Color SpeakerGray = Color.FromRgb(0xB4, 0xB4, 0xB4);

    private readonly Action _onClick;
    private readonly Action _onExit;
    private readonly Action _onUpdate;
    private readonly Action _onCheck;
    private readonly string? _version;
    private readonly HwndSource _window;
    private readonly IntPtr _icon;

    // Explorer sends this to every top-level window when it starts again, and its new taskbar has no icons yet.
    private readonly int _taskbarCreated = (int)RegisterWindowMessage("TaskbarCreated");
    private string? _updateText;
    private IntPtr _blueIcon;
    private bool _blue;

    /// <param name="onClick">Runs when the icon is left-clicked.</param>
    /// <param name="onExit">Runs when Exit is clicked.</param>
    /// <param name="onUpdate">Runs when the update item is clicked, once an update is found or ready.</param>
    /// <param name="onCheck">Runs when Check for updates is clicked.</param>
    /// <param name="version">The installed version, shown in the menu with Check for updates, or null to leave both out.</param>
    public TrayIcon(Action onClick, Action onExit, Action onUpdate, Action onCheck, string? version)
    {
        _onClick = onClick;
        _onExit = onExit;
        _onUpdate = onUpdate;
        _onCheck = onCheck;
        _version = version;
        _icon = LoadIcon();

        // A hidden top-level window rather than a message-only one, as only top-level windows hear that Explorer restarted.
        _window = new HwndSource(new HwndSourceParameters(Tip) { WindowStyle = 0, Width = 0, Height = 0 });
        _window.AddHook(WndProc);
        Add();
    }

    /// <summary>A warning notification, such as a battery running low.</summary>
    public void ShowNotification(string title, string message) => Notify(title, message, NiifWarning);

    /// <summary>A notification that only informs, such as the result of checking for updates.</summary>
    public void ShowInformation(string title, string message) => Notify(title, message, NiifInfo);

    /// <summary>Adds the item that installs the downloaded update, at the top of the menu.</summary>
    public void ShowUpdate(string version) => _updateText = $"Update to {version}";

    /// <summary>Adds the item that gets a version found by a check and installs it, at the top of the menu.</summary>
    public void ShowAvailable(string version) => _updateText = $"Install {version}";

    /// <summary>Removes the update item, once the update is dismissed.</summary>
    public void HideUpdate() => _updateText = null;

    /// <summary>Turns the Bluetooth symbol blue, for while headphones are connected, or back to white.</summary>
    public void ShowBlue(bool blue)
    {
        if (blue == _blue)
            return;

        // Drawn the first time it's needed, and kept.
        if (blue && _blueIcon == IntPtr.Zero)
            _blueIcon = DrawIcon(ConnectedBlue);

        _blue = blue;
        var data = NewData(NifIcon);
        data.Icon = CurrentIcon;
        Shell_NotifyIcon(NimModify, ref data);
    }

    private IntPtr CurrentIcon => _blue && _blueIcon != IntPtr.Zero ? _blueIcon : _icon;

    private void Add()
    {
        var data = NewData(NifMessage | NifIcon | NifTip | NifShowTip);
        data.CallbackMessage = CallbackMessage;
        data.Icon = CurrentIcon;
        data.Tip = Tip;
        Shell_NotifyIcon(NimAdd, ref data);

        data.Version = NotifyIconVersion4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    private void Notify(string title, string message, uint kind)
    {
        var data = NewData(NifInfo);
        data.InfoTitle = title;
        data.Info = message;
        data.InfoFlags = kind;
        Shell_NotifyIcon(NimModify, ref data);
    }

    private NotifyIconData NewData(uint flags) => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(),
        Window = _window.Handle,
        Id = IconId,
        Flags = flags,
    };

    private IntPtr WndProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == _taskbarCreated)
            Add();
        else if (message == CallbackMessage)
        {
            // With version 4 the low word says what happened, and the menu's position comes in wParam.
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case WmLeftButtonUp:
                    _onClick();
                    break;
                case WmContextMenu:
                    ShowMenu((short)(wParam.ToInt64() & 0xFFFF), (short)((wParam.ToInt64() >> 16) & 0xFFFF));
                    break;
            }

            handled = true;
        }

        return IntPtr.Zero;
    }

    // Built each time it opens, so it shows the update and whether the app starts with the system as they are now. The
    // window's settings and Task Manager can change the latter too.
    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        try
        {
            if (_updateText is not null)
            {
                AppendMenu(menu, MenuString, UpdateCommand, _updateText);
                // Bold, as what most people opening the menu then want.
                SetMenuDefaultItem(menu, UpdateCommand, 0);
                AppendMenu(menu, MenuSeparator, 0, null);
            }

            AppendMenu(menu, StartupRegistration.IsEnabled ? MenuChecked : MenuString, StartWithSystemCommand, "Start with the System");
            AppendMenu(menu, MenuSeparator, 0, null);
            if (_version is not null)
            {
                AppendMenu(menu, MenuString, CheckCommand, "Check for updates");
                AppendMenu(menu, MenuGrayed, 0, $"Version {_version}");
            }

            AppendMenu(menu, MenuString, ExitCommand, "Exit");

            // The menu only closes when something else is clicked if its window is in front, and the message after it
            // stops it closing straight away the next time.
            SetForegroundWindow(_window.Handle);
            var command = TrackPopupMenuEx(menu, TrackReturnCommand | TrackRightButton, x, y, _window.Handle, IntPtr.Zero);
            PostMessage(_window.Handle, WmNull, IntPtr.Zero, IntPtr.Zero);

            // Run after the menu's message handling ends, as Exit disposes of this window.
            if (command != 0)
                _window.Dispatcher.BeginInvoke(() => Run(command));
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void Run(int command)
    {
        switch (command)
        {
            case UpdateCommand:
                _onUpdate();
                break;
            case StartWithSystemCommand:
                StartupRegistration.SetEnabledAsync(!StartupRegistration.IsEnabled).Forget();
                break;
            case CheckCommand:
                _onCheck();
                break;
            case ExitCommand:
                _onExit();
                break;
        }
    }

    // An .ico holds several sizes. This takes the one Windows uses for small icons, or else the nearest larger one, or
    // failing that the largest.
    private static IntPtr LoadIcon()
    {
        using var stream = Application.GetResourceStream(IconUri).Stream;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var file = memory.ToArray();

        var wanted = GetSystemMetrics(SmallIconWidth);
        var count = BitConverter.ToUInt16(file, 4);
        var best = 0;
        var bestWidth = 0;
        for (var i = 0; i < count; i++)
        {
            // A width of 0 means 256.
            var entryWidth = file[6 + i * 16];
            var width = entryWidth == 0 ? 256 : entryWidth;
            var better = bestWidth < wanted ? width > bestWidth : width >= wanted && width < bestWidth;
            if (better)
            {
                best = i;
                bestWidth = width;
            }
        }

        var entry = 6 + best * 16;
        var length = BitConverter.ToInt32(file, entry + 8);
        var offset = BitConverter.ToInt32(file, entry + 12);
        return CreateIconFromResourceEx(file[offset..(offset + length)], (uint)length, true, IconFormatVersion, wanted, wanted, 0);
    }

    // The tray icon from TrayIcon.svg's shapes, with the Bluetooth symbol in the given color, at the small icon size.
    // The speaker has a gap cut around the symbol, so the symbol sits in front of it.
    private static IntPtr DrawIcon(Color symbolColor)
    {
        var size = GetSystemMetrics(SmallIconWidth);

        // As in the .svg, the symbol is almost full height with bold lines, so it reads at 16 pixels, and the speaker
        // is shrunk into the bottom-right corner.
        var symbol = Geometry.Parse("M6 7 L18 17 L12 22 V2 L18 7 L6 17");
        var symbolPlace = new TransformGroup { Children = { new ScaleTransform(0.92, 0.92), new TranslateTransform(-3.9, -0.3) } };
        var gap = symbol.GetWidenedPathGeometry(RoundPen(Brushes.Black, 6.6));
        gap.Transform = symbolPlace;

        var cone = Geometry.Parse("M10.5,15.6 H13.2 L16.8,12.6 V22.6 L13.2,19.6 H10.5 Z");
        var speaker = new GeometryGroup { FillRule = FillRule.Nonzero };
        speaker.Children.Add(cone);
        speaker.Children.Add(cone.GetWidenedPathGeometry(RoundPen(Brushes.Black, 1.3)));
        speaker.Children.Add(Geometry.Parse("M18.8,15.4 A3.4,3.4 0 0 1 18.8,19.8").GetWidenedPathGeometry(RoundPen(Brushes.Black, 2.4)));
        speaker.Children.Add(Geometry.Parse("M21,13.2 A6.2,6.2 0 0 1 21,22").GetWidenedPathGeometry(RoundPen(Brushes.Black, 2.4)));
        speaker.Transform = new TransformGroup { Children = { new ScaleTransform(0.775, 0.775), new TranslateTransform(5.4, 5.4) } };
        var cutSpeaker = Geometry.Combine(speaker, gap, GeometryCombineMode.Exclude, null);

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(size / 24.0, size / 24.0));
            context.DrawGeometry(new SolidColorBrush(SpeakerGray), null, cutSpeaker);
            context.PushTransform(symbolPlace);
            context.DrawGeometry(null, RoundPen(new SolidColorBrush(symbolColor), 3.3), symbol);
            context.Pop();
            context.Pop();
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        // Windows takes a PNG as an icon image, the same way the .ico's own images can be stored.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var png = new MemoryStream();
        encoder.Save(png);
        var bytes = png.ToArray();
        return CreateIconFromResourceEx(bytes, (uint)bytes.Length, true, IconFormatVersion, size, size, 0);
    }

    private static Pen RoundPen(Brush brush, double thickness) => new(brush, thickness)
    {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round,
    };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, int id, string? text);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(IntPtr menu, int id, uint byPosition);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconFromResourceEx(byte[] data, uint size, [MarshalAs(UnmanagedType.Bool)] bool isIcon, uint version, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    public void Dispose()
    {
        // Removing it first stops a dead icon lingering in the tray until the mouse passes over it.
        var data = NewData(0);
        Shell_NotifyIcon(NimDelete, ref data);
        _window.RemoveHook(WndProc);
        _window.Dispose();
        DestroyIcon(_icon);
        if (_blueIcon != IntPtr.Zero)
            DestroyIcon(_blueIcon);
    }
}
