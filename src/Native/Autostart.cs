using System;
using System.IO;
using System.Windows.Forms;
using CyberFish.Core;
using Microsoft.Win32;

namespace CyberFish.Native
{
    /// <summary>
    /// 开机自启：只写 HKCU\...\Run 下自己的一个值，零 UAC、零管理员权限。
    /// 直接操作注册表 API，不经过 reg.exe（避免弹窗与注入风险）。
    /// </summary>
    internal static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CyberFish";

        /// <summary>旧版（Desk Fish）使用的值名：只在首次启动时用于一次性迁移。</summary>
        private const string LegacyValueName = "DeskFish";

        public static bool IsEnabled()
        {
            try
            {
                string legacy;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    string v = k.GetValue(ValueName) as string;
                    if (!string.IsNullOrEmpty(v)) return true;

                    // 新值不存在：旧值若存在且命令指向本程序，就迁移到新值名（迁移一次后不再触发）。
                    legacy = k.GetValue(LegacyValueName) as string;
                    if (string.IsNullOrEmpty(legacy) || !CommandTargetsThisApp(legacy)) return false;
                }
                return MigrateLegacyValue();
            }
            catch (Exception ex)
            {
                Log.Error("Autostart.IsEnabled", ex);
                return false;
            }
        }

        /// <summary>把旧值名的启动项改写为新值名：先按新值名写入当前 exe，再删除旧值。异常记日志并吞掉。</summary>
        private static bool MigrateLegacyValue()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return false;
                    k.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
                    k.DeleteValue(LegacyValueName, false);
                }
                Log.Write("开机自启：已从旧值名 " + LegacyValueName + " 迁移到 " + ValueName);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Autostart.MigrateLegacyValue", ex);
                return false;
            }
        }

        /// <summary>注册表启动命令是否指向本程序：当前 exe，或与其同目录的旧版 exe。</summary>
        private static bool CommandTargetsThisApp(string command)
        {
            string exe = Application.ExecutablePath;
            if (string.IsNullOrEmpty(exe)) return false;
            string cmdExe = FirstToken(command);
            if (cmdExe.Length == 0) return false;
            if (string.Equals(cmdExe, exe, StringComparison.OrdinalIgnoreCase)) return true;

            string dir = Path.GetDirectoryName(exe);
            string cmdDir = Path.GetDirectoryName(cmdExe);
            return !string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(cmdDir)
                && string.Equals(dir, cmdDir, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>取命令行第一个参数（支持带引号的路径）。</summary>
        private static string FirstToken(string command)
        {
            if (string.IsNullOrEmpty(command)) return "";
            string s = command.Trim();
            if (s.Length == 0) return "";
            if (s[0] == '"')
            {
                int end = s.IndexOf('"', 1);
                return end > 1 ? s.Substring(1, end - 1) : "";
            }
            int space = s.IndexOf(' ');
            return space > 0 ? s.Substring(0, space) : s;
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return false;
                    if (enabled)
                    {
                        k.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
                    }
                    else
                    {
                        k.DeleteValue(ValueName, false);
                    }
                }
                return IsEnabled() == enabled;
            }
            catch (Exception ex)
            {
                Log.Error("Autostart.SetEnabled", ex);
                return false;
            }
        }

        private static string BuildCommand()
        {
            string exe = Application.ExecutablePath;
            return "\"" + exe + "\" --autostart";
        }
    }
}
