using System.Text.Json;
using ProximusGate.Models;

namespace ProximusGate.Core;

public class ConfigRepository
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _configDir;
    private readonly string _configPath;
    private readonly object _lock = new();

    public AppConfigData Data { get; private set; } = new();

    public ConfigRepository()
    {
        _configDir = AppRuntime.DataDirectory;
        _configPath = Path.Combine(_configDir, "config.json");
        try { Directory.CreateDirectory(_configDir); } catch { }
        Load();
    }

    public string ConfigDir => _configDir;
    public string ConfigPath => _configPath;

    private static AppConfigData CreateDefaultData()
    {
        var data = new AppConfigData();
        if (AppRuntime.IsPortable)
        {
            // Portable mode: never touch host PC autostart, and closing window exits & restores network cleanly
            data.Settings.AutoConnectOnBoot = false;
            data.Settings.MinimizeToTray = false;
        }
        return data;
    }

    public void Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_configPath))
            {
                Data = CreateDefaultData();
                Save();
                return;
            }
            try
            {
                var json = File.ReadAllText(_configPath);
                Data = JsonSerializer.Deserialize<AppConfigData>(json, JsonOpts) ?? CreateDefaultData();
                Data.Proxies ??= new List<ProxyProfile>();
                Data.Settings ??= new AppSettings();
                Data.Settings.SplitTunnelDomains ??= new List<string>();
                if (AppRuntime.IsPortable)
                {
                    Data.Settings.AutoConnectOnBoot = false;
                }
            }
            catch
            {
                Data = CreateDefaultData();
            }
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(_configDir);
                var json = JsonSerializer.Serialize(Data, JsonOpts);
                File.WriteAllText(_configPath, json);
            }
            catch
            {
                // Ignore if running from read-only media
            }
        }
    }

    public ProxyProfile? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_lock)
        {
            return Data.Proxies.FirstOrDefault(p => p.Id == id);
        }
    }

    public void UpsertProxy(ProxyProfile profile)
    {
        lock (_lock)
        {
            int idx = Data.Proxies.FindIndex(p => p.Id == profile.Id);
            if (idx >= 0)
            {
                Data.Proxies[idx] = profile;
            }
            else
            {
                Data.Proxies.Add(profile);
            }
            if (string.IsNullOrWhiteSpace(Data.SelectedProxyId))
            {
                Data.SelectedProxyId = profile.Id;
            }
            Save();
        }
    }

    public void DeleteProxy(string id)
    {
        lock (_lock)
        {
            Data.Proxies.RemoveAll(p => p.Id == id);
            if (Data.SelectedProxyId == id)
                Data.SelectedProxyId = Data.Proxies.FirstOrDefault()?.Id;
            if (Data.LastConnectedProxyId == id)
                Data.LastConnectedProxyId = Data.Proxies.FirstOrDefault()?.Id;
            Save();
        }
    }

    public string ExportBackupJson()
    {
        lock (_lock)
        {
            return JsonSerializer.Serialize(Data, JsonOpts);
        }
    }

    public int ImportBackupJson(string jsonText)
    {
        var trimmed = (jsonText ?? string.Empty).Trim();
        List<ProxyProfile> incoming = new();

        if (trimmed.StartsWith("["))
        {
            incoming = JsonSerializer.Deserialize<List<ProxyProfile>>(trimmed, JsonOpts) ?? new();
        }
        else if (trimmed.StartsWith("{"))
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.TryGetProperty("proxies", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                incoming = JsonSerializer.Deserialize<List<ProxyProfile>>(arr.GetRawText(), JsonOpts) ?? new();
            }
            if (doc.RootElement.TryGetProperty("settings", out var sEl) && sEl.ValueKind == JsonValueKind.Object)
            {
                if (!AppRuntime.IsPortable && sEl.TryGetProperty("autoConnectOnBoot", out var b1) && b1.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    Data.Settings.AutoConnectOnBoot = b1.GetBoolean();
                if (sEl.TryGetProperty("autoFailover", out var b2) && b2.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    Data.Settings.AutoFailover = b2.GetBoolean();
                if (sEl.TryGetProperty("lanBypass", out var b3) && b3.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    Data.Settings.LanBypass = b3.GetBoolean();
                if (sEl.TryGetProperty("splitTunnelDomains", out var dArr) && dArr.ValueKind == JsonValueKind.Array)
                {
                    var domains = dArr.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString()!.Trim())
                        .Where(x => !string.IsNullOrEmpty(x))
                        .ToList();
                    if (domains.Count > 0) Data.Settings.SplitTunnelDomains = domains;
                }
            }
        }
        else
        {
            throw new FormatException("Неверный формат JSON файла.");
        }

        int count = 0;
        lock (_lock)
        {
            foreach (var p in incoming)
            {
                if (string.IsNullOrWhiteSpace(p.Host) || p.Port is < 1 or > 65535) continue;
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString();

                int existing = Data.Proxies.FindIndex(x =>
                    x.Id == p.Id ||
                    (string.Equals(x.Host, p.Host, StringComparison.OrdinalIgnoreCase) &&
                     x.Port == p.Port &&
                     x.Protocol == p.Protocol));

                if (existing >= 0)
                {
                    p.Id = Data.Proxies[existing].Id;
                    Data.Proxies[existing] = p;
                }
                else
                {
                    Data.Proxies.Add(p);
                }
                count++;
            }

            if (string.IsNullOrWhiteSpace(Data.SelectedProxyId) && Data.Proxies.Count > 0)
            {
                Data.SelectedProxyId = Data.Proxies[0].Id;
            }
            Save();
        }
        return count;
    }
}
