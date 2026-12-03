using System.Net.Sockets;
using System.Text;
using ProximusGate.Models;

namespace ProximusGate.Core;

public static class ProxyTunnelClient
{
    public static async Task<TcpClient> OpenTunnelAsync(
        ProxyProfile profile,
        string targetHost,
        int targetPort,
        int timeoutMs,
        CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeoutMs);
        var token = linkedCts.Token;

        try
        {
            await client.ConnectAsync(profile.Host, profile.Port, token).ConfigureAwait(false);
            var stream = client.GetStream();

            if (profile.Protocol == ProxyProtocol.SOCKS5)
            {
                await PerformSocks5HandshakeAsync(stream, profile, targetHost, targetPort, token).ConfigureAwait(false);
            }
            else
            {
                await PerformHttpConnectHandshakeAsync(stream, profile, targetHost, targetPort, token).ConfigureAwait(false);
            }

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task PerformSocks5HandshakeAsync(
        NetworkStream stream,
        ProxyProfile profile,
        string targetHost,
        int targetPort,
        CancellationToken ct)
    {
        bool hasAuth = !string.IsNullOrWhiteSpace(profile.Username);
        byte[] greet = hasAuth
            ? new byte[] { 0x05, 0x02, 0x00, 0x02 }
            : new byte[] { 0x05, 0x01, 0x00 };

        await stream.WriteAsync(greet, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        byte[] methodResp = await ReadExactAsync(stream, 2, ct).ConfigureAwait(false);
        if (methodResp[0] != 0x05)
            throw new InvalidOperationException("Некорректный ответ SOCKS5 сервера");

        switch (methodResp[1])
        {
            case 0x00:
                break;
            case 0x02:
                if (!hasAuth)
                    throw new InvalidOperationException("SOCKS5 требует логин и пароль");
                byte[] uBytes = Encoding.UTF8.GetBytes(profile.Username);
                byte[] pBytes = Encoding.UTF8.GetBytes(profile.Password ?? string.Empty);
                if (uBytes.Length > 255 || pBytes.Length > 255)
                    throw new InvalidOperationException("Слишком длинный логин или пароль");

                byte[] authReq = new byte[3 + uBytes.Length + pBytes.Length];
                authReq[0] = 0x01;
                authReq[1] = (byte)uBytes.Length;
                Buffer.BlockCopy(uBytes, 0, authReq, 2, uBytes.Length);
                authReq[2 + uBytes.Length] = (byte)pBytes.Length;
                Buffer.BlockCopy(pBytes, 0, authReq, 3 + uBytes.Length, pBytes.Length);

                await stream.WriteAsync(authReq, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);

                byte[] authResp = await ReadExactAsync(stream, 2, ct).ConfigureAwait(false);
                if (authResp[1] != 0x00)
                    throw new InvalidOperationException("Неверный логин или пароль SOCKS5");
                break;
            case 0xFF:
                throw new InvalidOperationException("SOCKS5 отклонил метод авторизации");
            default:
                throw new InvalidOperationException($"Неподдерживаемый метод SOCKS5: {methodResp[1]}");
        }

        // CONNECT with ATYP=0x03 (domain name) so DNS resolves remotely on the proxy server
        byte[] hostBytes = Encoding.UTF8.GetBytes(targetHost);
        if (hostBytes.Length > 255)
            throw new InvalidOperationException("Слишком длинное имя хоста");

        byte[] req = new byte[7 + hostBytes.Length];
        req[0] = 0x05;
        req[1] = 0x01; // CONNECT
        req[2] = 0x00; // RSV
        req[3] = 0x03; // DOMAINNAME
        req[4] = (byte)hostBytes.Length;
        Buffer.BlockCopy(hostBytes, 0, req, 5, hostBytes.Length);
        req[5 + hostBytes.Length] = (byte)((targetPort >> 8) & 0xFF);
        req[6 + hostBytes.Length] = (byte)(targetPort & 0xFF);

        await stream.WriteAsync(req, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        byte[] repHead = await ReadExactAsync(stream, 4, ct).ConfigureAwait(false);
        if (repHead[0] != 0x05 || repHead[1] != 0x00)
            throw new InvalidOperationException($"SOCKS5 отказ подключения (код {repHead[1]})");

        switch (repHead[3])
        {
            case 0x01:
                await ReadExactAsync(stream, 4, ct).ConfigureAwait(false);
                break;
            case 0x03:
                byte[] lenByte = await ReadExactAsync(stream, 1, ct).ConfigureAwait(false);
                await ReadExactAsync(stream, lenByte[0], ct).ConfigureAwait(false);
                break;
            case 0x04:
                await ReadExactAsync(stream, 16, ct).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException($"Неизвестный ATYP SOCKS5: {repHead[3]}");
        }
        await ReadExactAsync(stream, 2, ct).ConfigureAwait(false); // BND.PORT
    }

    private static async Task PerformHttpConnectHandshakeAsync(
        NetworkStream stream,
        ProxyProfile profile,
        string targetHost,
        int targetPort,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append("CONNECT ").Append(targetHost).Append(':').Append(targetPort).Append(" HTTP/1.1\r\n");
        sb.Append("Host: ").Append(targetHost).Append(':').Append(targetPort).Append("\r\n");
        sb.Append("Proxy-Connection: Keep-Alive\r\n");
        if (!string.IsNullOrWhiteSpace(profile.Username))
        {
            var cred = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{profile.Username}:{profile.Password}"));
            sb.Append("Proxy-Authorization: Basic ").Append(cred).Append("\r\n");
        }
        sb.Append("\r\n");

        byte[] reqBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        byte[]? headerBytes = await ReadHttpHeadersAsync(stream, 16384, ct).ConfigureAwait(false);
        if (headerBytes == null)
            throw new InvalidOperationException("Прокси закрыл соединение");

        string headerText = Encoding.Latin1.GetString(headerBytes);
        string statusLine = headerText.Split('\n')[0].Trim();
        if (statusLine.Contains(" 407"))
            throw new InvalidOperationException("Ошибка авторизации HTTP-прокси (407)");
        if (!statusLine.Contains(" 200"))
            throw new InvalidOperationException($"HTTP CONNECT отказ: {statusLine}");
    }

    public static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
    {
        byte[] buf = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int n = await stream.ReadAsync(buf.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException("Соединение закрыто удалённой стороной");
            offset += n;
        }
        return buf;
    }

    /// <summary>
    /// Reads HTTP headers byte-by-byte until \r\n\r\n so no bytes past the header boundary are consumed.
    /// </summary>
    public static async Task<byte[]?> ReadHttpHeadersAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream(512);
        byte[] one = new byte[1];
        int state = 0;
        while (ms.Length < maxBytes)
        {
            int n = await stream.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0) return ms.Length == 0 ? null : ms.ToArray();
            byte b = one[0];
            ms.WriteByte(b);
            state = state switch
            {
                0 => b == 13 ? 1 : 0,
                1 => b == 10 ? 2 : (b == 13 ? 1 : 0),
                2 => b == 13 ? 3 : 0,
                3 => b == 10 ? 4 : 0,
                _ => 0
            };
            if (state == 4) return ms.ToArray();
        }
        return ms.ToArray();
    }
}
