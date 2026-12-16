using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BluetoothAudioManager.App.Services;

/// <summary>
/// Gives memory back to Windows a little while after the window hides. .NET keeps memory it has freed for later use,
/// and WPF keeps what it drew the window with, so the app would otherwise hold on to what it needed while the window was
/// showing for as long as it sits in the tray.
/// </summary>
internal sealed class MemoryTrimmer
{
    // Long enough that quickly reopening the window doesn't have to load back what was just given up.
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(10);

    private readonly DispatcherTimer _timer = new() { Interval = Delay };

    /// <summary>Creates a trimmer that waits for <see cref="Schedule"/>.</summary>
    public MemoryTrimmer() => _timer.Tick += (_, _) => Trim();

    /// <summary>Trims once the delay has passed, starting the wait again if one was already under way.</summary>
    public void Schedule()
    {
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Cancels a trim that hasn't happened yet, such as when the window shows again.</summary>
    public void Cancel() => _timer.Stop();

    private void Trim()
    {
        _timer.Stop();

        // Aggressive also compacts the large-object heap and hands freed memory back to Windows, rather than keeping it for later.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();

        // Asks Windows to move the app's pages out of RAM. Those still in use come back on their own the next time
        // they're touched, so this only frees what the app isn't using.
        using var process = Process.GetCurrentProcess();
        SetProcessWorkingSetSize(process.Handle, -1, -1);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimumSize, nint maximumSize);
}
