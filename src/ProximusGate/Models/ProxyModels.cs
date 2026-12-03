using System.Text.Json.Serialization;

namespace ProximusGate.Models;

public enum ProxyProtocol
{
    SOCKS5,
    HTTP
}

public enum SplitTunnelMode
{
    ALL,
    EXCLUDE,
    INCLUDE
}

public class ProxyProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("protocol")]
    public string ProtocolRaw { get; set; } = "SOCKS5";

    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    [JsonPropertyName("port")]
    public int Port { get; set; } = 1080;

    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("countryName")]
    public string CountryName { get; set; } = string.Empty;

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = string.Empty;

    [JsonPropertyName("exitIp")]
    public string ExitIp { get; set; } = string.Empty;

    [JsonPropertyName("latencyMs")]
    public int LatencyMs { get; set; } = -1;

    [JsonIgnore]
    public string LastError { get; set; } = string.Empty;

    [JsonIgnore]
    public ProxyProtocol Protocol
    {
        get => ProtocolRaw.Trim().ToUpperInvariant() is "HTTP" or "HTTPS" or "HTTP/HTTPS" or "HTTP/S"
            ? ProxyProtocol.HTTP
            : ProxyProtocol.SOCKS5;
        set => ProtocolRaw = value == ProxyProtocol.HTTP ? "HTTP" : "SOCKS5";
    }

    [JsonIgnore]
    public string ProtocolLabel => Protocol == ProxyProtocol.HTTP ? "HTTP/HTTPS" : "SOCKS5";

    public string DisplayName() => string.IsNullOrWhiteSpace(Name) ? $"{Host}:{Port}" : Name.Trim();

    public string CountryLabel()
    {
        if (string.IsNullOrWhiteSpace(CountryName)) return "—";
        var cc = string.IsNullOrWhiteSpace(CountryCode) ? "" : $"[{CountryCode.Trim().ToUpperInvariant()}] ";
        return $"{cc}{CountryName.Trim()}";
    }

    public ProxyProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        ProtocolRaw = ProtocolRaw,
        Host = Host,
        Port = Port,
        Username = Username,
        Password = Password,
        CountryName = CountryName,
        CountryCode = CountryCode,
        ExitIp = ExitIp,
        LatencyMs = LatencyMs,
        LastError = LastError
    };

    /// <summary>
    /// Parses socks5://user:pass@ip:port, http://user:pass@ip:port, user:pass@ip:port, ip:port:user:pass, ip:port
    /// </summary>
    public static ProxyProfile? ParseQuickString(string raw, ProxyProtocol defaultProtocol = ProxyProtocol.SOCKS5)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        if (trimmed.Contains("://"))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
                !string.IsNullOrWhiteSpace(uri.Host) &&
                uri.Port is >= 1 and <= 65535)
            {
                var proto = uri.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? ProxyProtocol.HTTP
                    : ProxyProtocol.SOCKS5;
                string user = string.Empty, pass = string.Empty;
                if (!string.IsNullOrEmpty(uri.UserInfo))
                {
                    int idx = uri.UserInfo.IndexOf(':');
                    if (idx >= 0)
                    {
                        user = Uri.UnescapeDataString(uri.UserInfo[..idx]);
                        pass = Uri.UnescapeDataString(uri.UserInfo[(idx + 1)..]);
                    }
                    else
                    {
                        user = Uri.UnescapeDataString(uri.UserInfo);
                    }
                }
                var name = string.IsNullOrEmpty(uri.Fragment)
                    ? string.Empty
                    : Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));

                return new ProxyProfile
                {
                    Name = name,
                    Protocol = proto,
                    Host = uri.Host,
                    Port = uri.Port,
                    Username = user,
                    Password = pass
                };
            }
            return null;
        }

        if (trimmed.Contains('@'))
        {
            int at = trimmed.LastIndexOf('@');
            var creds = trimmed[..at];
            var ep = trimmed[(at + 1)..];
            var epParts = ep.Split(':');
            if (epParts.Length == 2 && int.TryParse(epParts[1].Trim(), out int port) && port is >= 1 and <= 65535)
            {
                var host = epParts[0].Trim();
                if (string.IsNullOrEmpty(host)) return null;
                int c = creds.IndexOf(':');
                var user = c >= 0 ? creds[..c] : creds;
                var pass = c >= 0 ? creds[(c + 1)..] : string.Empty;
                return new ProxyProfile
                {
                    Protocol = defaultProtocol,
                    Host = host,
                    Port = port,
                    Username = user.Trim(),
                    Password = pass
                };
            }
            return null;
        }

        var parts = trimmed.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out int p2) && p2 is >= 1 and <= 65535)
        {
            var host = parts[0].Trim();
            if (string.IsNullOrEmpty(host)) return null;
            return new ProxyProfile { Protocol = defaultProtocol, Host = host, Port = p2 };
        }
        if (parts.Length >= 4 && int.TryParse(parts[1].Trim(), out int p4) && p4 is >= 1 and <= 65535)
        {
            var host = parts[0].Trim();
            if (string.IsNullOrEmpty(host)) return null;
            var user = parts[2].Trim();
            var pass = string.Join(":", parts.Skip(3));
            return new ProxyProfile
            {
                Protocol = defaultProtocol,
                Host = host,
                Port = p4,
                Username = user,
                Password = pass
            };
        }

        return null;
    }
}

public class AppSettings
{
    [JsonPropertyName("autoConnectOnBoot")]
    public bool AutoConnectOnBoot { get; set; } = true;

    [JsonPropertyName("autoFailover")]
    public bool AutoFailover { get; set; } = true;

    [JsonPropertyName("lanBypass")]
    public bool LanBypass { get; set; } = true;

    [JsonPropertyName("minimizeToTray")]
    public bool MinimizeToTray { get; set; } = true;

    [JsonPropertyName("splitTunnelMode")]
    public string SplitTunnelModeRaw { get; set; } = "ALL";

    [JsonPropertyName("splitTunnelDomains")]
    public List<string> SplitTunnelDomains { get; set; } = new()
    {
        "*.ru",
        "*.рф",
        "*sberbank.*",
        "*gosuslugi.*",
        "*kinopoisk.*"
    };

    [JsonIgnore]
    public SplitTunnelMode SplitTunnelMode
    {
        get => Enum.TryParse<SplitTunnelMode>(SplitTunnelModeRaw, true, out var m) ? m : SplitTunnelMode.ALL;
        set => SplitTunnelModeRaw = value.ToString();
    }
}

public class AppConfigData
{
    [JsonPropertyName("app")]
    public string App { get; set; } = "ProximusGate";

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("selectedProxyId")]
    public string? SelectedProxyId { get; set; }

    [JsonPropertyName("lastConnectedProxyId")]
    public string? LastConnectedProxyId { get; set; }

    [JsonPropertyName("proxies")]
    public List<ProxyProfile> Proxies { get; set; } = new();

    [JsonPropertyName("settings")]
    public AppSettings Settings { get; set; } = new();
}
