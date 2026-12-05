using System.Net;

namespace CaptMate.Core.Networking;

public enum NmeaTransportProtocol
{
    TcpClient,
    UdpListener
}

/// <summary>
/// Saved description of one NMEA network source. This is configuration only;
/// it does not open sockets or start background connections.
/// </summary>
public sealed record NmeaConnectionProfile(
    string Id,
    string Name,
    NmeaTransportProtocol Protocol,
    int Port,
    string? Host = null,
    string? LocalAddress = null,
    string? MulticastGroup = null,
    bool AutoReconnect = true,
    bool Enabled = true)
{
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(Id))
            errors.Add("A stable source ID is required.");

        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("A display name is required.");

        if (Port is < 1 or > 65535)
            errors.Add("Port must be between 1 and 65535.");

        if (Protocol == NmeaTransportProtocol.TcpClient)
        {
            if (string.IsNullOrWhiteSpace(Host))
                errors.Add("A host name or IP address is required for a TCP source.");

            if (!string.IsNullOrWhiteSpace(MulticastGroup))
                errors.Add("A multicast group can only be configured for a UDP listener.");

            if (!string.IsNullOrWhiteSpace(LocalAddress) &&
                !IPAddress.TryParse(LocalAddress, out _))
                errors.Add("The local bind address must be a valid IP address.");
        }
        else if (Protocol == NmeaTransportProtocol.UdpListener)
        {
            if (AutoReconnect)
                errors.Add("Automatic reconnect is only applicable to TCP sources.");

            if (!string.IsNullOrWhiteSpace(Host))
                errors.Add("A UDP listener does not use a remote host field.");

            if (!string.IsNullOrWhiteSpace(LocalAddress) &&
                (!IPAddress.TryParse(LocalAddress, out var local) ||
                 local.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
                errors.Add("The UDP local bind address must be a valid IPv4 address.");

            if (!string.IsNullOrWhiteSpace(MulticastGroup))
            {
                if (!IPAddress.TryParse(MulticastGroup, out var group) ||
                    group.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                    group.GetAddressBytes()[0] is < 224 or > 239)
                    errors.Add("The multicast group must be a valid IPv4 multicast address.");
            }
        }
        else
        {
            errors.Add("The transport protocol is not supported.");
        }

        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}
