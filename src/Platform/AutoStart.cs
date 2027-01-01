using System;
using Microsoft.Win32;

namespace NetTraffic.Platform
{
    /// <summary>
    /// Per-user startup entry in HKCU\...\Run. No elevation is required.
    /// </summary>
    public static class AutoStart
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "NetTrafficMeter";
        private const string AppKeyPath = @"Software\NetTrafficMeter";
        private const string InitializedValueName = "AutoStartInitialized";

        public static string GetCommand(string executablePath, string arguments)
        {
            string command = "\"" + executablePath + "\"";
            if (!string.IsNullOrEmpty(arguments)) command += " " + arguments;
            return command;
        }

        public static bool IsEnabled(string executablePath, string arguments)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    string value = key.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(value)
                        && string.Equals(value.Trim(), GetCommand(executablePath, arguments), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(string executablePath, string arguments, bool enabled)
        {
            if (enabled)
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) throw new InvalidOperationException("无法打开开机启动注册表项。");
                    key.SetValue(ValueName, GetCommand(executablePath, arguments), RegistryValueKind.String);
                }
            }
            else
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(ValueName, false);
                }
            }
            MarkDefaultInitialized();
        }

        /// <summary>
        /// Applies the "auto-start on by default" policy exactly once. After the
        /// first launch, the user's own choice in the tray menu is respected.
        /// </summary>
        public static bool EnsureDefaultEnabled(string executablePath, string arguments)
        {
            if (IsDefaultInitialized()) return false;
            SetEnabled(executablePath, arguments, true);
            return true;
        }

        private static bool IsDefaultInitialized()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppKeyPath, false))
                {
                    if (key == null) return false;
                    object value = key.GetValue(InitializedValueName);
                    return value is int && (int)value == 1;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void MarkDefaultInitialized()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppKeyPath))
            {
                if (key != null) key.SetValue(InitializedValueName, 1, RegistryValueKind.DWord);
            }
        }
    }
}
