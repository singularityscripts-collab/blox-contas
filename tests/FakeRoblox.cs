using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace BugHunt;

/// <summary>
/// Roblox's site made of a few lines, inside this test. The browser is told that every address is here or nowhere,
/// so the account's window is seen working for real without anything leaving the PC.
/// </summary>
sealed class FakeRoblox : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate;

    /// <summary>Answers a path with a status, where it sends the browser to, and a page.</summary>
    public Func<string, (int Status, string? Location, string Body)> Answer { get; set; } = _ => (200, null, "");
    public List<string> Asked { get; } = new();

    public FakeRoblox()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=www.roblox.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        _listener.Start();
        _ = ListenAsync();
    }

    /// <summary>For the browser: nothing but Roblox and Google's sign-in exists, and both are this.</summary>
    public string Arguments => $"--host-resolver-rules=\"MAP www.roblox.com 127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}, MAP accounts.google.com 127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}, MAP * ~NOTFOUND\" --ignore-certificate-errors --disable-background-networking";

    private async Task ListenAsync()
    {
        try
        {
            while (true)
                _ = TalkAsync(await _listener.AcceptTcpClientAsync());
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task TalkAsync(TcpClient client)
    {
        try
        {
            using (client)
            await using (var stream = new SslStream(client.GetStream()))
            {
                await stream.AuthenticateAsServerAsync(_certificate);
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                if (await reader.ReadLineAsync() is not { } first)
                    return;
                while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                string path = first.Split(' ')[1];
                lock (Asked) Asked.Add(path);
                var (status, location, body) = path == "/favicon.ico" ? (404, null, "") : Answer(path);
                byte[] page = Encoding.UTF8.GetBytes(body);
                string head = $"HTTP/1.1 {status} x\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: {page.Length}\r\n{(location is null ? "" : $"Location: {location}\r\n")}\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(page);
            }
        }
        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _listener.Stop();
        _certificate.Dispose();
    }
}
