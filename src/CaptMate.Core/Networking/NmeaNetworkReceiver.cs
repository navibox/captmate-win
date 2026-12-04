using System.Net;
using System.Net.Sockets;

namespace CaptMate.Core.Networking;

public sealed record NmeaReceivedLine(
    string Line,
    string SourceId,
    DateTimeOffset ReceivedAt,
    string RemoteEndpoint);

/// <summary>
/// Receives NMEA 0183 lines from a TCP server or a UDP socket.
/// The caller owns cancellation and decides how received lines are parsed.
/// </summary>
public static class NmeaNetworkReceiver
{
    private const int ReadBufferSize = 4096;

    public static async Task RunTcpClientAsync(
        string host,
        int port,
        Func<NmeaReceivedLine, ValueTask> onLine,
        string sourceId,
        CancellationToken cancellationToken,
        Func<string, ValueTask>? onConnected = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(onLine);
        ValidatePort(port);

        using var client = new TcpClient();
        await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);

        var remote = client.Client.RemoteEndPoint?.ToString() ?? host;
        if (onConnected is not null)
            await onConnected(remote).ConfigureAwait(false);

        await using var stream = client.GetStream();
        var buffer = new byte[ReadBufferSize];
        var framer = new NmeaLineFramer();

        while (true)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0)
                return;

            var receivedAt = DateTimeOffset.UtcNow;
            var lines = framer.Feed(buffer.AsSpan(0, count));
            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await onLine(new NmeaReceivedLine(line, sourceId, receivedAt, remote)).ConfigureAwait(false);
            }
        }
    }

    public static async Task RunUdpListenerAsync(
        int port,
        Func<NmeaReceivedLine, ValueTask> onLine,
        string sourceId,
        CancellationToken cancellationToken,
        IPAddress? localAddress = null,
        IPAddress? multicastGroup = null,
        Func<IPEndPoint, ValueTask>? onListening = null)
    {
        ArgumentNullException.ThrowIfNull(onLine);
        ValidatePort(port);

        if (multicastGroup is not null &&
            (!IsIpv4Multicast(multicastGroup) || multicastGroup.AddressFamily != AddressFamily.InterNetwork))
            throw new ArgumentException("Only IPv4 multicast groups are supported.", nameof(multicastGroup));

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(new IPEndPoint(localAddress ?? IPAddress.Any, port));

        if (multicastGroup is not null)
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                new MulticastOption(multicastGroup, localAddress ?? IPAddress.Any));

        if (onListening is not null)
            await onListening((IPEndPoint)socket.LocalEndPoint!).ConfigureAwait(false);

        var buffer = new byte[ReadBufferSize];
        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);

        while (true)
        {
            var result = await socket.ReceiveFromAsync(
                buffer.AsMemory(), SocketFlags.None, remote, cancellationToken).ConfigureAwait(false);

            var sender = result.RemoteEndPoint.ToString() ?? "unknown";
            var receivedAt = DateTimeOffset.UtcNow;
            var framer = new NmeaLineFramer();
            var lines = framer.Feed(buffer.AsMemory(0, result.ReceivedBytes).ToArray()).ToList();
            lines.AddRange(framer.CompletePendingLine());

            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await onLine(new NmeaReceivedLine(line, sourceId, receivedAt, sender)).ConfigureAwait(false);
            }
        }
    }

    private static bool IsIpv4Multicast(IPAddress address)
    {
        var firstOctet = address.GetAddressBytes()[0];
        return firstOctet is >= 224 and <= 239;
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
    }
}
