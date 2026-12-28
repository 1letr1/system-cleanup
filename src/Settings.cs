using Microsoft.Win32;

namespace SystemCleanup;

internal static class Settings
{
    private const string Key = @"HKEY_CURRENT_USER\Software\SystemCleanup";

    public static bool AutoClean
    {
        get => Registry.GetValue(Key, "AutoClean", 0) is 1;
        set => Registry.SetValue(Key, "AutoClean", value ? 1 : 0);
    }
}

internal static class Autostart
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "SystemCleanup";
    private static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            return key?.GetValue(Name) is not null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>Если программу перенесли в другую папку, автозапуск должен указывать на новое место.</summary>
    public static void RefreshPath()
    {
        if (Enabled) Enabled = true;
    }
}
