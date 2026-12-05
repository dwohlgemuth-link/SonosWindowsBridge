using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SonosWindowsBridge.Core.Events;

/// <summary>
/// Minimaler HTTP-Empfänger für GENA-NOTIFY. Bewusst auf TcpListener-Basis: plattformneutral und ohne URL-ACL.
/// </summary>
internal sealed class GenaNotifyListener : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 1024 * 1024;

    private readonly TcpListener _listener;
    private readonly IPAddress _player;
    private readonly string _path = "/gena/" + Guid.NewGuid().ToString("N");

    public GenaNotifyListener(IPAddress player, int playerPort)
    {
        _player = player;

        // Ein verbundener UDP-Socket verrät die lokale Adresse der Route zum Player (sendet nichts).
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Connect(player, playerPort);
        var local = ((IPEndPoint)probe.LocalEndPoint!).Address;

        _listener = new TcpListener(local, 0);
        _listener.Start();

        var endpoint = (IPEndPoint)_listener.LocalEndpoint;
        CallbackUri = new UriBuilder(Uri.UriSchemeHttp, endpoint.Address.ToString(), endpoint.Port, _path).Uri;
    }

    public Uri CallbackUri { get; }

    /// <summary>Verarbeitet Verbindungen nacheinander, damit Events in Reihenfolge bleiben.</summary>
    public async Task RunAsync(Action<string> onBody, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                if (client.Client.RemoteEndPoint is not IPEndPoint remote || !remote.Address.Equals(_player))
                {
                    continue;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));

                var body = await HandleAsync(client.GetStream(), timeout.Token).ConfigureAwait(false);
                if (body is not null)
                {
                    onBody(body);
                }
            }
            catch (OperationCanceledException)
            {
                // Beenden oder hängende Verbindung; die Schleifenbedingung entscheidet.
            }
            catch (IOException)
            {
                // Verbindung vom Player abgebrochen.
            }
            catch (SocketException)
            {
                // Einzelne fehlgeschlagene Annahme.
            }
        }
    }

    public void Dispose() => _listener.Dispose();

    private async Task<string?> HandleAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var received = new MemoryStream();
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0 || received.Length > MaxHeaderBytes)
            {
                return null;
            }

            received.Write(buffer, 0, read);
            headerEnd = received.GetBuffer().AsSpan(0, (int)received.Length).IndexOf("\r\n\r\n"u8);
        }

        var lines = Encoding.ASCII.GetString(received.GetBuffer(), 0, headerEnd).Split("\r\n");
        var length = -1;
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator > 0
                && line.AsSpan(0, separator).Trim().Equals("CONTENT-LENGTH", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                length = parsed;
            }
        }

        if (!lines[0].StartsWith($"NOTIFY {_path} ", StringComparison.Ordinal) || length is < 0 or > MaxBodyBytes)
        {
            await RespondAsync(stream, "400 Bad Request", cancellationToken).ConfigureAwait(false);
            return null;
        }

        var body = new byte[length];
        var bodyStart = headerEnd + 4;
        var buffered = Math.Min(length, (int)received.Length - bodyStart);
        received.GetBuffer().AsSpan(bodyStart, buffered).CopyTo(body);
        await stream.ReadExactlyAsync(body.AsMemory(buffered), cancellationToken).ConfigureAwait(false);

        await RespondAsync(stream, "200 OK", cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(body);
    }

    private static ValueTask RespondAsync(NetworkStream stream, string status, CancellationToken cancellationToken) =>
        stream.WriteAsync(
            Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"),
            cancellationToken);
}
