using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Threading;
using CicloDraft.IO;

namespace CicloDraft;

/// <summary>
/// Server MCP dentro il programma (come in Fusion 360): «Streamable HTTP» su http://127.0.0.1:PORTA/mcp.
/// Ogni richiesta viene eseguita sul thread dell'interfaccia, sul progetto aperto nella finestra.
/// Ascolta solo sull'indirizzo locale 127.0.0.1: dagli altri computer non si raggiunge.
/// </summary>
public sealed class McpHost : IDisposable
{
    // un piccolo server HTTP su TcpListener: niente permessi di amministratore e lo stesso codice su Windows e Mac
    TcpListener? _listener;
    public int Port { get; private set; }
    public bool Running => _listener != null;
    public string Url => $"http://127.0.0.1:{Port}/mcp";

    public bool Start(McpServer.ILiveHost host)
    {
        if (Running) return true;
        McpServer.Live = host;
        int first = int.TryParse(Environment.GetEnvironmentVariable("CICLODRAFT_MCP_PORT"), out var ep) ? ep : McpBridge.DefaultPort;
        for (int port = first; port < first + 20; port++)
        {
            var l = new TcpListener(IPAddress.Loopback, port);
            try { l.Start(); }
            catch { continue; }
            _listener = l; Port = port;
            McpBridge.WriteInfo(port);
            _ = Task.Run(() => Loop(l));
            return true;
        }
        return false;
    }

    public void Stop()
    {
        var l = _listener; _listener = null;
        try { l?.Stop(); } catch { }
        McpBridge.DeleteInfo();
    }

    public void Dispose() => Stop();

    async Task Loop(TcpListener l)
    {
        while (_listener == l)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(); }
            catch { break; }
            _ = Task.Run(() => Serve(c));
        }
    }

    static bool LocalName(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var h = host.ToLowerInvariant();
        return h == "localhost" || h == "127.0.0.1" || h == "[::1]" || h == "::1";
    }

    static async Task<string?> ReadLine(Stream s)
    {
        var b = new List<byte>();
        while (true)
        {
            var one = new byte[1];
            if (await s.ReadAsync(one) == 0) return b.Count > 0 ? Encoding.ASCII.GetString(b.ToArray()) : null;
            if (one[0] == '\n') break;
            if (one[0] != '\r') b.Add(one[0]);
            if (b.Count > 16384) return null;
        }
        return Encoding.ASCII.GetString(b.ToArray());
    }

    static async Task ReadExactly(Stream s, byte[] buf)
    {
        int got = 0;
        while (got < buf.Length) { int n = await s.ReadAsync(buf.AsMemory(got)); if (n == 0) throw new IOException(); got += n; }
    }

    static async Task Write(Stream s, int code, string reason, string? json, string? extra = null)
    {
        var body = json != null ? Encoding.UTF8.GetBytes(json) : Array.Empty<byte>();
        var head = $"HTTP/1.1 {code} {reason}\r\nContent-Length: {body.Length}\r\nConnection: keep-alive\r\n"
                   + (json != null ? "Content-Type: application/json; charset=utf-8\r\n" : "") + (extra ?? "") + "\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        if (body.Length > 0) await s.WriteAsync(body);
        await s.FlushAsync();
    }

    async Task Serve(TcpClient c)
    {
        using var client = c;
        var s = c.GetStream();
        try
        {
            while (true)   // keep-alive: più richieste sulla stessa connessione
            {
                var first = await ReadLine(s);
                if (string.IsNullOrEmpty(first)) return;
                var parts = first.Split(' ');
                if (parts.Length < 2) return;
                string method = parts[0], target = parts[1];
                var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await ReadLine(s)))
                {
                    int i = line.IndexOf(':');
                    if (i > 0) h[line[..i].Trim()] = line[(i + 1)..].Trim();
                }
                byte[] body;
                if (h.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                {
                    var ms = new MemoryStream();
                    while (true)
                    {
                        var sz = (await ReadLine(s) ?? "0").Split(';')[0].Trim();
                        int n = Convert.ToInt32(sz.Length == 0 ? "0" : sz, 16);
                        if (n == 0) { while (!string.IsNullOrEmpty(await ReadLine(s))) { } break; }
                        var chunk = new byte[n]; await ReadExactly(s, chunk); ms.Write(chunk); await ReadLine(s);
                    }
                    body = ms.ToArray();
                }
                else
                {
                    int len = h.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var v) ? v : 0;
                    if (len < 0 || len > 64 << 20) return;
                    body = new byte[len]; await ReadExactly(s, body);
                }

                // solo dal computer stesso; e niente pagine web di altri siti (protezione dal «DNS rebinding»)
                h.TryGetValue("Host", out var host);
                var hostName = host == null ? null : (host.StartsWith('[') ? host[..(host.IndexOf(']') + 1)] : host.Split(':')[0]);
                h.TryGetValue("Origin", out var origin);
                bool okOrigin = string.IsNullOrEmpty(origin) || origin == "null" || (Uri.TryCreate(origin, UriKind.Absolute, out var ou) && LocalName(ou.Host));
                if (!LocalName(hostName) || !okOrigin) { await Write(s, 403, "Forbidden", null); continue; }
                var path = target.Split('?')[0].TrimEnd('/');
                if (path != "/mcp") { await Write(s, 404, "Not Found", null); continue; }
                if (method != "POST") { await Write(s, 405, "Method Not Allowed", null, "Allow: POST\r\n"); continue; }

                var text = Encoding.UTF8.GetString(body);
                var reply = await Dispatcher.UIThread.InvokeAsync(() => McpServer.HandleTextAsync(text));
                if (reply == null) await Write(s, 202, "Accepted", null);
                else await Write(s, 200, "OK", reply);
                if (h.TryGetValue("Connection", out var conn) && conn.Equals("close", StringComparison.OrdinalIgnoreCase)) return;
            }
        }
        catch { }
    }
}
