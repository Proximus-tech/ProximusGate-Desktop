using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace ProximusGate.Core;

public static class SystemProxyManager
{
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "ProximusGate";

    private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
    private const int INTERNET_OPTION_REFRESH = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private class ProxyBackup
    {
        public int ProxyEnable { get; set; }
        public string? ProxyServer { get; set; }
        public string? ProxyOverride { get; set; }
    }

    private static ProxyBackup? _memoryBackup;

    private static string GetBackupPath()
    {
        if (AppRuntime.IsPortable)
        {
            // Keep transient host-PC network backup per machine in %TEMP% (deleted on disconnect),
            // never carrying PC A's proxy state onto PC B via the USB flash drive.
            return Path.Combine(Path.GetTempPath(), "proximusgate_portable_net_backup.json");
        }
        var dir = AppRuntime.DataDirectory;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "win_proxy_backup.json");
    }

    public static void EnableSystemProxy(int localPort, bool lanBypass)
    {
        using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть ветку реестра Internet Settings.");

        var backupPath = GetBackupPath();
        if (_memoryBackup == null && !File.Exists(backupPath))
        {
            var currentServer = key.GetValue("ProxyServer")?.ToString();
            if (currentServer == null || !currentServer.StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase))
            {
                var backup = new ProxyBackup
                {
                    ProxyEnable = key.GetValue("ProxyEnable") is int pe ? pe : 0,
                    ProxyServer = currentServer,
                    ProxyOverride = key.GetValue("ProxyOverride")?.ToString()
                };
                _memoryBackup = backup;
                try { File.WriteAllText(backupPath, JsonSerializer.Serialize(backup)); } catch { }
            }
        }

        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", $"127.0.0.1:{localPort}", RegistryValueKind.String);

        var overrideStr = lanBypass
            ? "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;*.local;<local>"
            : "localhost;127.0.0.1;<local>";
        key.SetValue("ProxyOverride", overrideStr, RegistryValueKind.String);

        NotifySystem();
    }

    public static void RestoreSystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true);
            if (key == null) return;

            var backupPath = GetBackupPath();
            ProxyBackup? backup = _memoryBackup;
            if (backup == null && File.Exists(backupPath))
            {
                try
                {
                    backup = JsonSerializer.Deserialize<ProxyBackup>(File.ReadAllText(backupPath));
                }
                catch { }
            }

            if (backup != null)
            {
                key.SetValue("ProxyEnable", backup.ProxyEnable, RegistryValueKind.DWord);
                if (backup.ProxyServer != null)
                    key.SetValue("ProxyServer", backup.ProxyServer, RegistryValueKind.String);
                else
                    key.DeleteValue("ProxyServer", throwOnMissingValue: false);

                if (backup.ProxyOverride != null)
                    key.SetValue("ProxyOverride", backup.ProxyOverride, RegistryValueKind.String);
                else
                    key.DeleteValue("ProxyOverride", throwOnMissingValue: false);
            }
            else
            {
                var currentServer = key.GetValue("ProxyServer")?.ToString() ?? "";
                if (currentServer.StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                }
            }

            _memoryBackup = null;
            if (File.Exists(backupPath))
            {
                try { File.Delete(backupPath); } catch { }
            }

            NotifySystem();
        }
        catch
        {
        }
    }

    public static void SetAutostart(bool enabled)
    {
        // Portable version NEVER touches host PC Windows autostart registry
        if (AppRuntime.IsPortable) return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppRunName, $"\"{exePath}\" --autostart", RegistryValueKind.String);
                }
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }
        }
        catch
        {
        }
    }

    private static void NotifySystem()
    {
        InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
    }
}
