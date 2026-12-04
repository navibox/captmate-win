using System.Net;
using System.Net.Sockets;

namespace CaptMate.Core.Networking;

/// <summary>
/// Owns independent TCP/UDP NMEA source sessions. Each source has its own
/// cancellation lifetime, status stream and source identity.
/// </summary>
public sealed class NmeaSourceManager : IAsyncDisposable
{
    private readonly Dictionary<string, SourceSession> _sessions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public async Task StartAsync(
        NmeaConnectionProfile profile,
        Func<NmeaReceivedLine, ValueTask> onLine,
        Func<NmeaConnectionStatus, ValueTask> onStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(onLine);
        ArgumentNullException.ThrowIfNull(onStatus);

        var errors = profile.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(profile));
        if (!profile.Enabled)
            throw new InvalidOperationException("The NMEA source is disabled.");

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessions.ContainsKey(profile.Id))
                throw new InvalidOperationException($"A source with ID '{profile.Id}' is already running.");

            var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var session = new SourceSession(profile, linked);
            _sessions.Add(profile.Id, session);
            session.RunTask = Task.Run(() => RunSessionAsync(session, onLine, onStatus));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        SourceSession? session;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _sessions.Remove(sourceId, out session);
        }
        finally
        {
            _gate.Release();
        }

        if (session is null)
            return;

        await session.Cancellation.CancelAsync().ConfigureAwait(false);
        if (session.RunTask is not null)
        {
            try { await session.RunTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        session.Cancellation.Dispose();
    }

    public async Task StopAllAsync()
    {
        string[] ids;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { ids = _sessions.Keys.ToArray(); }
        finally { _gate.Release(); }

        foreach (var id in ids)
            await StopAsync(id).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        finally
        {
            _gate.Release();
        }

        await StopAllAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private static async Task RunSessionAsync(
        SourceSession session,
        Func<NmeaReceivedLine, ValueTask> onLine,
        Func<NmeaConnectionStatus, ValueTask> onStatus)
    {
        var profile = session.Profile;
        var token = session.Cancellation.Token;
        var attempt = 0;

        try
        {
            if (profile.Protocol == NmeaTransportProtocol.TcpClient && profile.AutoReconnect)
            {
                await NmeaTcpReconnectClient.RunAsync(
                    profile.Host!, profile.Port, onLine, profile.Id, onStatus, token).ConfigureAwait(false);
                return;
            }

            attempt = 1;
            await onStatus(new NmeaConnectionStatus(
                NmeaConnectionState.Connecting, DateTimeOffset.UtcNow, attempt,
                $"Starting {profile.Protocol} source '{profile.Name}'.")).ConfigureAwait(false);

            if (profile.Protocol == NmeaTransportProtocol.TcpClient)
            {
                await NmeaNetworkReceiver.RunTcpClientAsync(
                    profile.Host!, profile.Port, onLine, profile.Id, token,
                    remote => onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Connected, DateTimeOffset.UtcNow, attempt, remote)))
                    .ConfigureAwait(false);

                if (!token.IsCancellationRequested)
                    await onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Disconnected, DateTimeOffset.UtcNow, attempt,
                        "The remote server closed the connection.")).ConfigureAwait(false);
            }
            else
            {
                var localAddress = string.IsNullOrWhiteSpace(profile.LocalAddress)
                    ? IPAddress.Any
                    : IPAddress.Parse(profile.LocalAddress);
                var multicastGroup = string.IsNullOrWhiteSpace(profile.MulticastGroup)
                    ? null
                    : IPAddress.Parse(profile.MulticastGroup);

                await NmeaNetworkReceiver.RunUdpListenerAsync(
                    profile.Port, onLine, profile.Id, token, localAddress, multicastGroup,
                    endpoint => onStatus(new NmeaConnectionStatus(
                        NmeaConnectionState.Listening, DateTimeOffset.UtcNow, attempt,
                        $"Listening on {endpoint}.") )).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await onStatus(new NmeaConnectionStatus(
                NmeaConnectionState.Disconnected, DateTimeOffset.UtcNow, attempt,
                "Source stopped.")).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is SocketException or IOException or ArgumentException or InvalidOperationException)
        {
            await onStatus(new NmeaConnectionStatus(
                NmeaConnectionState.Disconnected, DateTimeOffset.UtcNow, attempt,
                exception.Message)).ConfigureAwait(false);
        }
    }

    private sealed class SourceSession(NmeaConnectionProfile profile, CancellationTokenSource cancellation)
    {
        public NmeaConnectionProfile Profile { get; } = profile;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task? RunTask { get; set; }
    }
}
