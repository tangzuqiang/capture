using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Shiying
{
    static class StartupRegistration
    {
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "Shiying";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    string value = key.GetValue(ValueName) as string;
                    return !string.IsNullOrWhiteSpace(value);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool TryEnable(out string error)
        {
            error = "";
            try
            {
                string exe = Application.ExecutablePath;
                if (string.IsNullOrEmpty(exe))
                {
                    error = "无法取得程序路径。";
                    return false;
                }

                string command = "\"" + exe + "\"";
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        error = "无法打开启动项注册表。";
                        return false;
                    }

                    key.SetValue(ValueName, command);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryDisable(out string error)
        {
            error = "";
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        return true;
                    }

                    key.DeleteValue(ValueName, false);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}