using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace CicloDraft.IO;

/// <summary>
/// Piccolo server HTTPS sulla rete locale per il visore (Meta Quest): il browser del visore apre la pagina WebXR e
/// scarica la scena. Il WebXR funziona solo su HTTPS, quindi il server usa un certificato creato dal programma
/// (autofirmato, salvato nella cartella delle impostazioni): il visore lo segnala la prima volta e basta accettarlo.
/// Serve solo file in sola lettura (pagina, scena, texture); non riceve dati.
/// </summary>
public sealed class VrServer : IDisposable
{
    public const int DefaultPort = 47830;
    TcpListener? _listener;
    CancellationTokenSource? _cts;
    X509Certificate2? _cert;
    volatile VrScene? _scene;
    public int Port { get; private set; }
    public bool Running => _listener != null;
    /// <summary>Richieste ricevute (per mostrare che il visore si è collegato).</summary>
    public int Requests;
    public event Action<string>? Connected;

    public void SetScene(VrScene s) => _scene = s;

    public void Start()
    {
        if (_listener != null) return;
        _cert ??= LoadOrCreateCert();
        for (int p = DefaultPort; p < DefaultPort + 20; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, p);
                l.Start();
                _listener = l; Port = p;
                break;
            }
            catch (SocketException) { }
        }
        if (_listener == null) throw new InvalidOperationException("Nessuna porta libera tra " + DefaultPort + " e " + (DefaultPort + 19) + ".");
        _cts = new CancellationTokenSource();
        _ = AcceptLoop(_listener, _cts.Token);
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    public void Dispose() => Stop();

    /// <summary>Indirizzi IPv4 del PC sulla rete locale (quelli da scrivere nel visore), i più probabili per primi.</summary>
    public static List<string> LocalAddresses()
    {
        var res = new List<(string ip, int rank)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                bool virt = d.Contains("virtual") || d.Contains("vmware") || d.Contains("hyper-v") || d.Contains("vethernet") || d.Contains("docker") || d.Contains("wsl") || d.Contains("vpn") || d.Contains("tap");
                bool hasGw = ni.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    if (b[0] == 127 || b[0] == 169) continue;
                    bool priv = b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
                    int rank = (virt ? 4 : 0) + (hasGw ? 0 : 2) + (priv ? 0 : 1) + (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 0);
                    res.Add((ua.Address.ToString(), rank));
                }
            }
        }
        catch { }
        return res.OrderBy(r => r.rank).Select(r => r.ip).Distinct().ToList();
    }

    async Task AcceptLoop(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => Handle(c, ct));
        }
    }

    async Task Handle(TcpClient client, CancellationToken ct)
    {
        using var _c = client;
        client.NoDelay = true;
        try
        {
            using var ssl = new SslStream(client.GetStream(), false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _cert,
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.None,   // decide il sistema (TLS 1.2/1.3)
                ClientCertificateRequired = false
            }, ct);
            // più richieste sulla stessa connessione (keep-alive)
            for (int n = 0; n < 200 && !ct.IsCancellationRequested; n++)
            {
                var head = await ReadHead(ssl, ct);
                if (head == null) break;
                var first = head.Split("\r\n")[0].Split(' ');
                if (first.Length < 2) break;
                string method = first[0], path = Uri.UnescapeDataString(first[1].Split('?')[0]);
                bool close = head.Contains("Connection: close", StringComparison.OrdinalIgnoreCase);
                Interlocked.Increment(ref Requests);
                if (path == "/" ) Connected?.Invoke((client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "");
                var (status, type, body) = Route(path);
                var sb = new StringBuilder();
                sb.Append($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n");
                sb.Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n");
                sb.Append(close ? "Connection: close\r\n\r\n" : "Connection: keep-alive\r\n\r\n");
                await ssl.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
                if (method != "HEAD") await ssl.WriteAsync(body, ct);
                await ssl.FlushAsync(ct);
                if (close) break;
            }
        }
        catch { /* visore che chiude, certificato rifiutato, ecc. */ }
    }

    static async Task<string?> ReadHead(Stream s, CancellationToken ct)
    {
        var buf = new List<byte>(1024);
        var one = new byte[1];
        while (buf.Count < 16384)
        {
            int r = await s.ReadAsync(one, ct);
            if (r <= 0) return null;
            buf.Add(one[0]);
            int k = buf.Count;
            if (k >= 4 && buf[k - 4] == 13 && buf[k - 3] == 10 && buf[k - 2] == 13 && buf[k - 1] == 10) return Encoding.ASCII.GetString(buf.ToArray());
        }
        return null;
    }

    (string, string, byte[]) Route(string path)
    {
        var sc = _scene;
        switch (path)
        {
            case "/": case "/index.html": return ("200 OK", "text/html; charset=utf-8", Page());
            case "/scena.json": return sc == null ? NotReady() : ("200 OK", "application/json", sc.Json);
            case "/scena.bin": return sc == null ? NotReady() : ("200 OK", "application/octet-stream", sc.Bin);
            case "/versione": return ("200 OK", "text/plain", Encoding.ASCII.GetBytes((sc?.Version ?? 0).ToString()));
        }
        if (path.StartsWith("/t/") && path.EndsWith(".png") && sc != null && sc.Textures.TryGetValue(path[3..^4], out var png))
            return ("200 OK", "image/png", png);
        return ("404 Not Found", "text/plain", Encoding.ASCII.GetBytes("non trovato"));
    }

    static (string, string, byte[]) NotReady() => ("503 Service Unavailable", "text/plain", Encoding.ASCII.GetBytes("scena in preparazione"));

    static byte[]? _page;
    internal static byte[] Page()
    {
        if (_page != null) return _page;
        using var s = typeof(VrServer).Assembly.GetManifestResourceStream("CicloDraft.Assets.vr.html")!;
        using var m = new MemoryStream(); s.CopyTo(m);
        return _page = m.ToArray();
    }

    static string SettingsDir()
    {
        var dir = Environment.GetEnvironmentVariable("CICLODRAFT_SETTINGS")
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CicloDraft");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Certificato del server: lo stesso a ogni avvio (così il visore lo riconosce), creato la prima volta.
    /// Vale per «CicloDraft» e per gli indirizzi locali del PC; dura 10 anni.
    /// </summary>
    static X509Certificate2 LoadOrCreateCert()
    {
        var file = Path.Combine(SettingsDir(), "visore-certificato.pfx");
        try
        {
            if (File.Exists(file))
            {
                var c = X509CertificateLoader.LoadPkcs12FromFile(file, null, X509KeyStorageFlags.Exportable);
                if (c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(30)) return c;
            }
        }
        catch { }
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=CicloDraft (rete locale)", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        foreach (var ip in LocalAddresses()) if (IPAddress.TryParse(ip, out var a)) san.AddIpAddress(a);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        using var tmp = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));
        var pfx = tmp.Export(X509ContentType.Pfx);
        try { File.WriteAllBytes(file, pfx); } catch { }
        // ricaricato da PFX: su Windows la chiave deve stare in un contenitore vero per SslStream
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }
}
