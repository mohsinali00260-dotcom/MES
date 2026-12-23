using System.Net.Security;
using System.Net.Sockets;
using System.Text;
namespace MES.EdgeGateway;

/// <summary>
/// Small MQTT 3.1.1 subscriber (QoS 0 and 1). A message is acknowledged only after the handler
/// has stored it, so the broker redelivers anything lost in a crash.
/// </summary>
public class MqttSubscriber(string host, int port, bool tls, string clientId, string topic, string? user, string? password)
{
    private readonly SemaphoreSlim _write = new(1, 1);

    private static byte[] Str(string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        return [(byte)(b.Length >> 8), (byte)b.Length, .. b];
    }

    private async Task SendAsync(Stream stream, byte header, byte[] body, CancellationToken stop)
    {
        var packet = new List<byte> { header };
        var length = body.Length;
        do { var digit = length % 128; length /= 128; packet.Add((byte)(length > 0 ? digit | 128 : digit)); } while (length > 0);
        packet.AddRange(body);
        await _write.WaitAsync(stop);
        try { await stream.WriteAsync(packet.ToArray(), stop); }
        finally { _write.Release(); }
    }

    private static async Task<(byte Header, byte[] Body)> ReadAsync(Stream stream, CancellationToken stop)
    {
        var one = new byte[1];
        await stream.ReadExactlyAsync(one, stop);
        var header = one[0];
        int length = 0, factor = 1;
        for (var i = 0; ; i++)
        {
            await stream.ReadExactlyAsync(one, stop);
            length += (one[0] & 127) * factor;
            if ((one[0] & 128) == 0) break;
            factor *= 128;
            if (i == 3) throw new InvalidDataException("Malformed packet length.");
        }
        if (length > 1_000_000) throw new InvalidDataException("Message too large.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, stop);
        return (header, body);
    }

    public async Task RunAsync(Action<string> onMessage, CancellationToken stop)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, stop);
        Stream stream = tcp.GetStream();
        if (tls)
        {
            var ssl = new SslStream(stream);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, stop);
            stream = ssl;
        }
        // Persistent session (clean session off) so the broker holds messages while we are down.
        var flags = (byte)((user is null ? 0 : 0x80) | (password is null ? 0 : 0x40));
        List<byte> connect = [.. Str("MQTT"), 4, flags, 0, 60, .. Str(clientId)];
        if (user is not null) connect.AddRange(Str(user));
        if (password is not null) connect.AddRange(Str(password));
        await SendAsync(stream, 0x10, connect.ToArray(), stop);
        var ack = await ReadAsync(stream, stop);
        if (ack.Header >> 4 != 2 || ack.Body[1] != 0) throw new IOException($"Broker refused the connection (code {ack.Body.LastOrDefault()}).");
        await SendAsync(stream, 0x82, [0, 1, .. Str(topic), 1], stop);
        Console.WriteLine($"Subscribed to {topic} on {host}:{port}");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var ping = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            while (await timer.WaitForNextTickAsync(linked.Token)) await SendAsync(stream, 0xC0, [], linked.Token);
        }, linked.Token);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var silence = CancellationTokenSource.CreateLinkedTokenSource(stop);
                silence.CancelAfter(TimeSpan.FromSeconds(90));
                var (header, body) = await ReadAsync(stream, silence.Token);
                if (header >> 4 == 9 && body[^1] == 0x80) throw new IOException("Broker refused the subscription.");
                if (header >> 4 != 3) continue;
                var qos = (header >> 1) & 3;
                var offset = 2 + (body[0] << 8 | body[1]);
                byte[] id = [];
                if (qos > 0) { id = body[offset..(offset + 2)]; offset += 2; }
                onMessage(Encoding.UTF8.GetString(body, offset, body.Length - offset));
                if (qos == 1) await SendAsync(stream, 0x40, id, stop);
            }
        }
        finally
        {
            linked.Cancel();
            try { await ping; } catch (Exception e) when (e is OperationCanceledException or IOException) { }
        }
    }
}
