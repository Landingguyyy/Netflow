using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace NetTraffic.Platform
{
    /// <summary>
    /// Reads the per-user Windows notification switches for the current
    /// desktop session. Unpackaged tray applications use the global toast
    /// switches, so both the legacy PushNotifications value and the newer
    /// Notifications\Settings value are checked.
    /// </summary>
    public static class WindowsNotifications
    {
        private const string PushKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        private const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

        public static bool IsToastEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PushKey))
                {
                    if (key != null && IsZero(key.GetValue("ToastEnabled"))) return false;
                }
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                {
                    if (key != null && IsZero(key.GetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED"))) return false;
                }
            }
            catch (Exception)
            {
                // If the registry cannot be read, fail open so the tray
                // notification path is still attempted.
            }
            return true;
        }

        private static bool IsZero(object value)
        {
            if (value == null) return false;
            try
            {
                return Convert.ToInt32(value) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void OpenSettings()
        {
            try
            {
                Process.Start("ms-settings:notifications");
            }
            catch (Exception)
            {
            }
        }
    }
}
