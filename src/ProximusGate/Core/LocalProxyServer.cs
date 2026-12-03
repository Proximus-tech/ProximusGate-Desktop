using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ProximusGate.Models;

namespace ProximusGate.Core;

/// <summary>
/// Local loopback HTTP/HTTPS proxy server (127.0.0.1:port) that routes Windows system traffic
/// through upstream SOCKS5 or HTTP/HTTPS proxies with authentication, LAN bypass, and Split Tunneling.
/// </summary>
public sealed class LocalProxyServer : IDisposable
{
    private readonly ProxyProfile _profile;
    private readonly AppSettings _settings;
    private readonly List<Regex> _domainRules;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public int LocalPort { get; private set; }

    public LocalProxyServer(ProxyProfile profile, AppSettings settings)
    {
        _profile = profile.Clone();
        _settings = settings;
        _domainRules = BuildDomainRegexes(settings.SplitTunnelDomains);
    }

    public int Start()
    {
        Stop();
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(256);
        LocalPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

        var token = _cts.Token;
        _ = Task.Run(() => AcceptLoopAsync(_listener, token), token);
        return LocalPort;
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        try { _cts?.Dispose(); } catch { }
        _cts = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                break;
            }
            client.NoDelay = true;
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var clientStream = client.GetStream();
                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                headerCts.CancelAfter(20000);

                byte[]? headerBytes = await ProxyTunnelClient.ReadHttpHeadersAsync(clientStream, 32768, headerCts.Token).ConfigureAwait(false);
                if (headerBytes == null || headerBytes.Length == 0) return;

                string headerText = Encoding.Latin1.GetString(headerBytes);
                string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return;

                string[] reqParts = lines[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (reqParts.Length < 3) return;

                string method = reqParts[0].ToUpperInvariant();
                string target = reqParts[1];
                string httpVer = reqParts[2];

                if (method == "CONNECT")
                {
                    if (!TryParseHostPort(target, 443, out string host, out int port)) return;

                    TcpClient? upstream = await OpenDestinationAsync(host, port, ct).ConfigureAwait(false);
                    if (upstream == null)
                    {
                        byte[] errResp = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await clientStream.WriteAsync(errResp, ct).ConfigureAwait(false);
                        return;
                    }

                    using (upstream)
                    {
                        byte[] okResp = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        await clientStream.WriteAsync(okResp, ct).ConfigureAwait(false);
                        await clientStream.FlushAsync(ct).ConfigureAwait(false);
                        await RelayBidirectionalAsync(client, upstream, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    Uri.TryCreate(target, UriKind.Absolute, out Uri? uri);
                    string? hostHeader = lines.Skip(1)
                        .FirstOrDefault(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                        ?.Substring(5).Trim();

                    string? rawHost = uri?.Host;
                    int port = uri != null && uri.Port > 0 ? uri.Port : 80;
                    if (string.IsNullOrWhiteSpace(rawHost) && !string.IsNullOrWhiteSpace(hostHeader))
                    {
                        if (TryParseHostPort(hostHeader, 80, out string hParsed, out int pParsed))
                        {
                            rawHost = hParsed;
                            port = pParsed;
                        }
                    }
                    if (string.IsNullOrWhiteSpace(rawHost)) return;

                    bool useProxy = ShouldUseProxy(rawHost);

                    if (useProxy && _profile.Protocol == ProxyProtocol.HTTP)
                    {
                        // Forward plain HTTP request directly to upstream HTTP proxy with Basic auth
                        using var upstream = new TcpClient { NoDelay = true };
                        using var connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        connCts.CancelAfter(10000);
                        await upstream.ConnectAsync(_profile.Host, _profile.Port, connCts.Token).ConfigureAwait(false);

                        var sb = new StringBuilder();
                        sb.Append(lines[0]).Append("\r\n");
                        for (int i = 1; i < lines.Length; i++)
                        {
                            var line = lines[i];
                            if (string.IsNullOrEmpty(line)) continue;
                            if (line.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase)) continue;
                            sb.Append(line).Append("\r\n");
                        }
                        if (!string.IsNullOrWhiteSpace(_profile.Username))
                        {
                            var cred = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_profile.Username}:{_profile.Password}"));
                            sb.Append("Proxy-Authorization: Basic ").Append(cred).Append("\r\n");
                        }
                        sb.Append("\r\n");

                        var upStream = upstream.GetStream();
                        byte[] outHdr = Encoding.Latin1.GetBytes(sb.ToString());
                        await upStream.WriteAsync(outHdr, ct).ConfigureAwait(false);
                        await upStream.FlushAsync(ct).ConfigureAwait(false);
                        await RelayBidirectionalAsync(client, upstream, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        TcpClient? upstream = await OpenDestinationAsync(rawHost, port, ct).ConfigureAwait(false);
                        if (upstream == null)
                        {
                            byte[] errResp = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            await clientStream.WriteAsync(errResp, ct).ConfigureAwait(false);
                            return;
                        }

                        using (upstream)
                        {
                            string relPath = uri != null ? uri.PathAndQuery : target;
                            if (string.IsNullOrEmpty(relPath)) relPath = "/";

                            var sb = new StringBuilder();
                            sb.Append(method).Append(' ').Append(relPath).Append(' ').Append(httpVer).Append("\r\n");
                            bool hasHost = false;
                            for (int i = 1; i < lines.Length; i++)
                            {
                                var line = lines[i];
                                if (string.IsNullOrEmpty(line)) continue;
                                if (line.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase) ||
                                    line.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) hasHost = true;
                                sb.Append(line).Append("\r\n");
                            }
                            if (!hasHost)
                            {
                                sb.Append("Host: ").Append(rawHost);
                                if (port != 80) sb.Append(':').Append(port);
                                sb.Append("\r\n");
                            }
                            sb.Append("\r\n");

                            var upStream = upstream.GetStream();
                            byte[] outHdr = Encoding.Latin1.GetBytes(sb.ToString());
                            await upStream.WriteAsync(outHdr, ct).ConfigureAwait(false);
                            await upStream.FlushAsync(ct).ConfigureAwait(false);
                            await RelayBidirectionalAsync(client, upstream, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch
            {
                // Ignore closed/reset client sockets
            }
        }
    }

    private async Task<TcpClient?> OpenDestinationAsync(string host, int port, CancellationToken ct)
    {
        try
        {
            if (!ShouldUseProxy(host))
            {
                var direct = new TcpClient { NoDelay = true };
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(10000);
                await direct.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
                return direct;
            }
            return await ProxyTunnelClient.OpenTunnelAsync(_profile, host, port, 10000, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private bool ShouldUseProxy(string host)
    {
        if (_settings.LanBypass && IsLanHost(host)) return false;

        return _settings.SplitTunnelMode switch
        {
            SplitTunnelMode.ALL => true,
            SplitTunnelMode.EXCLUDE => !MatchesAnyRule(host),
            SplitTunnelMode.INCLUDE => MatchesAnyRule(host),
            _ => true
        };
    }

    private bool MatchesAnyRule(string host)
    {
        if (_domainRules.Count == 0) return false;
        var h = host.Trim().Trim('[', ']').ToLowerInvariant();
        foreach (var rx in _domainRules)
        {
            if (rx.IsMatch(h)) return true;
        }
        return false;
    }

    private static List<Regex> BuildDomainRegexes(List<string>? rules)
    {
        var list = new List<Regex>();
        if (rules == null) return list;
        foreach (var raw in rules)
        {
            var r = raw.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(r) || r.StartsWith("#")) continue;
            // Allow plain domain like "youtube.com" to match both youtube.com and *.youtube.com
            string pattern;
            if (!r.Contains('*'))
            {
                pattern = "^(.*\\.)?" + Regex.Escape(r) + "$";
            }
            else
            {
                pattern = "^" + Regex.Escape(r).Replace("\\*", ".*") + "$";
            }
            try
            {
                list.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
            }
            catch { }
        }
        return list;
    }

    private static async Task RelayBidirectionalAsync(TcpClient client, TcpClient upstream, CancellationToken ct)
    {
        var cStream = client.GetStream();
        var uStream = upstream.GetStream();

        var t1 = CopyHalfAsync(cStream, uStream, upstream, ct);
        var t2 = CopyHalfAsync(uStream, cStream, client, ct);
        await Task.WhenAll(t1, t2).ConfigureAwait(false);
    }

    private static async Task CopyHalfAsync(NetworkStream from, NetworkStream to, TcpClient targetClient, CancellationToken ct)
    {
        byte[] buf = new byte[16384];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int n = await from.ReadAsync(buf, ct).ConfigureAwait(false);
                if (n <= 0) break;
                await to.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            }
        }
        catch
        {
        }
        finally
        {
            try { targetClient.Client.Shutdown(SocketShutdown.Send); } catch { }
        }
    }

    private static bool TryParseHostPort(string authority, int defaultPort, out string host, out int port)
    {
        host = string.Empty;
        port = defaultPort;
        var s = authority.Trim();
        if (string.IsNullOrEmpty(s)) return false;

        if (s.StartsWith("["))
        {
            int end = s.IndexOf(']');
            if (end < 0) return false;
            host = s.Substring(1, end - 1);
            var rest = s[(end + 1)..].TrimStart(':');
            if (!string.IsNullOrEmpty(rest) && int.TryParse(rest, out int p)) port = p;
            return !string.IsNullOrEmpty(host);
        }

        int idx = s.LastIndexOf(':');
        if (idx > 0 && int.TryParse(s[(idx + 1)..], out int parsedPort))
        {
            host = s[..idx];
            port = parsedPort;
            return !string.IsNullOrEmpty(host);
        }

        host = s;
        return true;
    }

    private static bool IsLanHost(string host)
    {
        var h = host.Trim().Trim('[', ']').ToLowerInvariant();
        if (h is "localhost" or "::1" || h.EndsWith(".local")) return true;
        if (IPAddress.TryParse(h, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = ip.GetAddressBytes();
                if (b[0] == 10) return true;
                if (b[0] == 127) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
        }
        return false;
    }
}
