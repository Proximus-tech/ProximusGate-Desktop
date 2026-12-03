using System.Diagnostics;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using ProximusGate.Models;

namespace ProximusGate.Core;

public class ProxyTestResult
{
    public bool Success { get; set; }
    public int LatencyMs { get; set; } = -1;
    public string ExitIp { get; set; } = string.Empty;
    public string CountryName { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
}

public static class ProxyTester
{
    public static async Task<ProxyTestResult> TestProxyAsync(ProxyProfile profile, CancellationToken ct = default)
    {
        // Primary: https://ipwho.is/
        var sw = Stopwatch.StartNew();
        try
        {
            string body = await HttpGetThroughProxyAsync(profile, "ipwho.is", 443, "/", useTls: true, ct).ConfigureAwait(false);
            sw.Stop();
            int latency = Math.Max(1, (int)sw.ElapsedMilliseconds);

            using var doc = ParseJsonBody(body);
            var root = doc.RootElement;
            bool ok = !root.TryGetProperty("success", out var sucEl) || sucEl.GetBoolean();
            string ip = root.TryGetProperty("ip", out var ipEl) ? (ipEl.GetString() ?? "") : "";
            if (ok && !string.IsNullOrWhiteSpace(ip))
            {
                return new ProxyTestResult
                {
                    Success = true,
                    LatencyMs = latency,
                    ExitIp = ip,
                    CountryName = root.TryGetProperty("country", out var cEl) ? (cEl.GetString() ?? "") : "",
                    CountryCode = root.TryGetProperty("country_code", out var ccEl) ? (ccEl.GetString() ?? "").ToUpperInvariant() : "",
                    City = root.TryGetProperty("city", out var ctEl) ? (ctEl.GetString() ?? "") : ""
                };
            }
        }
        catch
        {
            // Fallback to ip-api.com
        }

        var sw2 = Stopwatch.StartNew();
        try
        {
            string body = await HttpGetThroughProxyAsync(
                profile,
                "ip-api.com",
                80,
                "/json/?fields=status,country,countryCode,city,query",
                useTls: false,
                ct
            ).ConfigureAwait(false);
            sw2.Stop();
            int latency = Math.Max(1, (int)sw2.ElapsedMilliseconds);

            using var doc = ParseJsonBody(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var stEl) && stEl.GetString() == "success")
            {
                return new ProxyTestResult
                {
                    Success = true,
                    LatencyMs = latency,
                    ExitIp = root.TryGetProperty("query", out var qEl) ? (qEl.GetString() ?? "") : "",
                    CountryName = root.TryGetProperty("country", out var cEl) ? (cEl.GetString() ?? "") : "",
                    CountryCode = root.TryGetProperty("countryCode", out var ccEl) ? (ccEl.GetString() ?? "").ToUpperInvariant() : "",
                    City = root.TryGetProperty("city", out var ctEl) ? (ctEl.GetString() ?? "") : ""
                };
            }
            return new ProxyTestResult { Success = false, Error = "Ошибка ответа GeoIP" };
        }
        catch (Exception ex)
        {
            var msg = ex.Message;
            if (msg.Length > 60) msg = msg[..60];
            return new ProxyTestResult { Success = false, Error = string.IsNullOrWhiteSpace(msg) ? "Недоступен" : msg };
        }
    }

    public static async Task<bool> QuickHealthCheckAsync(ProxyProfile profile, CancellationToken ct = default)
    {
        try
        {
            using var client = await ProxyTunnelClient.OpenTunnelAsync(profile, "1.1.1.1", 443, 8000, ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> HttpGetThroughProxyAsync(
        ProxyProfile profile,
        string targetHost,
        int targetPort,
        string path,
        bool useTls,
        CancellationToken ct)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(10000);
        var token = linkedCts.Token;

        using var tcp = await ProxyTunnelClient.OpenTunnelAsync(profile, targetHost, targetPort, 8000, token).ConfigureAwait(false);
        Stream activeStream = tcp.GetStream();
        SslStream? ssl = null;

        try
        {
            if (useTls)
            {
                ssl = new SslStream(activeStream, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = targetHost
                }, token).ConfigureAwait(false);
                activeStream = ssl;
            }

            string req = $"GET {path} HTTP/1.0\r\nHost: {targetHost}\r\nUser-Agent: ProximusGate/1.0\r\nAccept: application/json\r\nConnection: close\r\n\r\n";
            byte[] reqBytes = Encoding.ASCII.GetBytes(req);
            await activeStream.WriteAsync(reqBytes, token).ConfigureAwait(false);
            await activeStream.FlushAsync(token).ConfigureAwait(false);

            using var ms = new MemoryStream();
            byte[] buf = new byte[4096];
            while (ms.Length < 256 * 1024)
            {
                int n = await activeStream.ReadAsync(buf, token).ConfigureAwait(false);
                if (n <= 0) break;
                ms.Write(buf, 0, n);
            }

            string full = Encoding.UTF8.GetString(ms.ToArray());
            int sep = full.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (sep < 0) throw new InvalidOperationException("Пустой ответ от сервера");
            string firstLine = full[..sep].Split('\n')[0].Trim();
            if (!firstLine.Contains(" 200")) throw new InvalidOperationException($"HTTP ошибка: {firstLine}");
            return full[(sep + 4)..];
        }
        finally
        {
            if (ssl != null) await ssl.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static JsonDocument ParseJsonBody(string body)
    {
        int start = body.IndexOf('{');
        int end = body.LastIndexOf('}');
        if (start < 0 || end <= start)
            throw new FormatException("Некорректный JSON ответ");
        return JsonDocument.Parse(body.Substring(start, end - start + 1));
    }
}
