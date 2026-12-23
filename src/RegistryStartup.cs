using System;
using System.Security;
using Microsoft.Win32;

namespace AsasfansLiveReminder
{
    internal static class RegistryStartup
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "AsasfansLiveReminder";

        public static void Apply(bool enabled, string executablePath)
        {
            try
            {
                if (!enabled)
                {
                    // Open for writing only when something actually has to be
                    // removed; a restricted token then fails only on real work.
                    using (RegistryKey read = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    {
                        if (read == null || read.GetValue(ValueName) == null) return;
                    }
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key != null) key.DeleteValue(ValueName, false);
                    }
                    return;
                }

                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    key.SetValue(
                        ValueName,
                        "\"" + executablePath + "\" --autostart",
                        RegistryValueKind.String);
                }
            }
            catch (SecurityException ex)
            {
                AppLog.Write("无权修改开机自启（可能被安全软件、组策略或沙箱限制）：" + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                AppLog.Write("无权修改开机自启（可能被安全软件、组策略或沙箱限制）：" + ex.Message);
            }
            catch (Exception ex)
            {
                AppLog.Error("写入开机自启设置失败", ex);
            }
        }
    }
}
