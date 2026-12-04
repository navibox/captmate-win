using System.Net.Sockets;

namespace CaptMate.Core.Networking;

public enum NmeaConnectionState
{
    Connecting,
    Connected,
    Reconnecting,
    Disconnected
}

public sealed record NmeaConnectionStatus(
    NmeaConnectionState State,
    DateTimeOffset ChangedAt,
    int Attempt,
    string? Detail = null);

/// <summary>
/// Runs a TCP NMEA client continuously, retrying after connection failures or remote closure.
/// Cancellation stops both the active receive operation and any pending retry delay.
/// </summary>
public static class NmeaTcpReconnectClient
{
    public static async Task RunAsync(
        string host,
        int port,
        Func<NmeaReceivedLine, ValueTask> onLine,
        string sourceId,
        Func<NmeaConnectionStatus, ValueTask> onStatus,
        CancellationToken cancellationToken,
        TimeSpan? initialRetryDelay = null,
        TimeSpan? maximumRetryDelay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(onLine);
        ArgumentNullException.ThrowIfNull(onStatus);

        var retryDelay = initialRetryDelay ?? TimeSpan.FromSeconds(1);
        var maxRetryDelay = maximumRetryDelay ?? TimeSpan.FromSeconds(30);
        if (retryDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(initialRetryDelay));
        if (maxRetryDelay < retryDelay)
            throw new ArgumentOutOfRangeException(nameof(maximumRetryDelay));

        var attempt = 0;
        var isFirstAttempt = true;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attempt++;

                await onStatus(new NmeaConnectionStatus(
                    isFirstAttempt ? NmeaConnectionState.Connecting : NmeaConnectionState.Reconnecting,
                    DateTimeOffset.UtcNow,
                    attempt,
                    isFirstAttempt ? "Starting TCP connection." : "Retrying TCP connection.")).ConfigureAwait(false);

                try
                {
                    await NmeaNetworkReceiver.RunTcpClientAsync(
                        host,
                        port,
                        onLine,
                        sourceId,
                        cancellationToken,
                        remote => onStatus(new NmeaConnectionStatus(
                            NmeaConnectionState.Connected,
                            DateTimeOffset.UtcNow,
                            attempt,
                            remote))).ConfigureAwait(false);

                    if (cancellationToken.IsCancellationRequested)
                        cancellationToken.ThrowIfCancellationRequested();

                    await onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Reconnecting,
                        DateTimeOffset.UtcNow,
                        attempt,
                        "The remote server closed the connection.")).ConfigureAwait(false);
                }
                catch (SocketException exception)
                {
                    await onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Reconnecting,
                        DateTimeOffset.UtcNow,
                        attempt,
                        exception.Message)).ConfigureAwait(false);
                }
                catch (IOException exception) when (exception is not InvalidDataException)
                {
                    await onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Reconnecting,
                        DateTimeOffset.UtcNow,
                        attempt,
                        exception.Message)).ConfigureAwait(false);
                }

                isFirstAttempt = false;
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
                retryDelay = TimeSpan.FromMilliseconds(
                    Math.Min(maxRetryDelay.TotalMilliseconds, Math.Max(1, retryDelay.TotalMilliseconds * 2)));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await onStatus(new NmeaConnectionStatus(
                NmeaConnectionState.Disconnected,
                DateTimeOffset.UtcNow,
                attempt,
                "Connection stopped by cancellation.")).ConfigureAwait(false);
            throw;
        }
    }
}
