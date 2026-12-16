using System.Runtime.InteropServices;

namespace BluetoothAudioManager.App.Interop;

/// <summary>Windows' NOTIFYICONDATAW, describing a tray icon to Shell_NotifyIcon.</summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NotifyIconData
{
    public int Size;
    public IntPtr Window;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public IntPtr Icon;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string Tip;

    public uint State;
    public uint StateMask;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string Info;

    // The notification's timeout before Windows Vista, and the icon's behaviour version since.
    public uint Version;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string InfoTitle;

    public uint InfoFlags;
    public Guid Item;
    public IntPtr BalloonIcon;
}
