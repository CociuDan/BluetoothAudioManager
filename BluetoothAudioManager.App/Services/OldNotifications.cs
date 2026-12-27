using System.IO;
using BluetoothAudioManager.Shared.Helpers;
using Microsoft.Win32;

namespace BluetoothAudioManager.App.Services;

/// <summary>
/// Removes what Windows kept for the update notification with buttons that earlier versions had. It was registered apart
/// from the tray icon's notifications, so the app was listed twice in Windows' notification settings.
/// </summary>
internal static class OldNotifications
{
    private const string AppIdsPath = @"Software\Classes\AppUserModelId";
    private const string ActivatorsPath = @"Software\Classes\CLSID";
    private const string SettingsPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    private const string PicturesFolder = @"ToastNotificationManagerCompat\Apps";

    /// <summary>Removes the registrations that start this app, for the current person. Does nothing once they're gone.</summary>
    public static void Remove()
    {
        try
        {
            using var appIds = Registry.CurrentUser.OpenSubKey(AppIdsPath, writable: true);
            if (appIds is null)
                return;

            foreach (var appId in appIds.GetSubKeyNames())
            {
                if (ActivatorOf(appIds, appId) is not { } activator || !StartsThisApp(activator))
                    continue;

                // The app ID goes last, as the rest is found through it, so anything that fails is tried again next time.
                using (var settings = Registry.CurrentUser.OpenSubKey(SettingsPath, writable: true))
                {
                    settings?.DeleteSubKeyTree(appId, throwOnMissingSubKey: false);
                }

                DeletePicture(activator);
                Registry.CurrentUser.DeleteSubKeyTree($@"{ActivatorsPath}\{activator:B}", throwOnMissingSubKey: false);
                appIds.DeleteSubKeyTree(appId, throwOnMissingSubKey: false);
                AppLog.Write("Removed the old update notification's entry from Windows' notification settings.");
            }
        }
        catch (Exception exception)
        {
            // Only an extra entry in Windows' settings, so the app carries on, and tries again the next time it starts.
            AppLog.Write($"Couldn't remove the old update notification's entry: {exception.Message}");
        }
    }

    // Read as a GUID, so nothing else written there can end up in the paths that are deleted.
    private static Guid? ActivatorOf(RegistryKey appIds, string appId)
    {
        using var key = appIds.OpenSubKey(appId);
        return Guid.TryParse(key?.GetValue("CustomActivator") as string, out var activator) ? activator : null;
    }

    // The registration names the program Windows starts when the notification is clicked.
    private static bool StartsThisApp(Guid activator)
    {
        using var server = Registry.CurrentUser.OpenSubKey($@"{ActivatorsPath}\{activator:B}\LocalServer32");
        return server?.GetValue(null) is string command
            && command.Contains(InstallLayout.AppExeName, StringComparison.OrdinalIgnoreCase);
    }

    private static void DeletePicture(Guid activator)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PicturesFolder, activator.ToString("D"));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
