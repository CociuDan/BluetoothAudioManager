using System.Diagnostics;
using System.IO;

namespace BluetoothAudioManager.App.Services;

/// <summary>
/// What the app did that's worth checking afterwards, in %LocalAppData%\BluetoothAudioManager\app.log: how long it took to
/// start, step by step, and every question it asked the updater, with the answer and how long it took. Its clock matches
/// the updater's log, so the two can be read side by side. Past a limit, the log moves to app.old.log and starts afresh,
/// so the last stretch before that is kept too.
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 512 * 1024;

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BluetoothAudioManager");

    private static readonly string FilePath = Path.Combine(Folder, "app.log");
    private static readonly string OldFilePath = Path.Combine(Folder, "app.old.log");

    // The log this replaced, which only had the start's timing.
    private static readonly string StartupLogPath = Path.Combine(Folder, "startup.log");

    private static readonly object Gate = new();

    /// <summary>Notes a step of starting up, with how long after the process started it was reached.</summary>
    public static void Mark(string step)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var elapsed = DateTime.Now - process.StartTime;
            Write($"{step}, {(int)elapsed.TotalMilliseconds} ms after start.");
        }
        catch (Exception)
        {
            // Logging must never stop the app.
        }
    }

    /// <summary>Notes something with the time it happened, such as Update now being chosen.</summary>
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                    File.Move(FilePath, OldFilePath, overwrite: true);

                if (File.Exists(StartupLogPath))
                    File.Delete(StartupLogPath);

                // With the process ID, as two copies can be open for a moment while the app restarts after an update.
                File.AppendAllText(
                    FilePath,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.ProcessId}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Logging must never stop the app.
        }
    }
}
