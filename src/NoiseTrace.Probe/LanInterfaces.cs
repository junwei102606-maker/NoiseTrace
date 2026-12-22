using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NoiseTrace.Probe;

/// <summary>Kind of network adapter, as far as the OS tells.</summary>
public enum LanInterfaceKind
{
    Ethernet,
    WiFi,
    Other,
}

/// <summary>One IPv4 address of this PC that a phone on the same network might reach.</summary>
public sealed record LanInterfaceInfo
{
    public required IPAddress Address { get; init; }
    /// <summary>Adapter name as shown in Windows ("Wi-Fi", "Ethernet 2").</summary>
    public required string Name { get; init; }
    /// <summary>Driver description ("Intel(R) Wi-Fi 6 AX201 160MHz").</summary>
    public string Description { get; init; } = "";
    public LanInterfaceKind Kind { get; init; }
    /// <summary>Subnet prefix length (24 for 255.255.255.0); 0 when unknown.</summary>
    public int PrefixLength { get; init; }
    /// <summary>The adapter has a default gateway, i.e. it is attached to a routed network.</summary>
    public bool HasGateway { get; init; }
    /// <summary>10/8, 172.16/12 or 192.168/16.</summary>
    public bool IsPrivateRange { get; init; }
    /// <summary>169.254/16: the adapter did not get an address from a router.</summary>
    public bool IsLinkLocal { get; init; }
    /// <summary>Looks like a virtual switch, hypervisor or VPN adapter; a phone is unlikely to reach it.</summary>
    public bool IsLikelyVirtual { get; init; }
    /// <summary>The address the OS would use for traffic to the internet.</summary>
    public bool IsDefaultRoute { get; init; }
}

/// <summary>Finds and ranks the IPv4 addresses the probe could listen on. Read-only: nothing is sent or changed.</summary>
public static class LanInterfaces
{
    private static readonly string[] VirtualMarkers =
    [
        "hyper-v", "vethernet", "wsl", "virtualbox", "vmware", "virtual", "tap-", "tap ", "tunnel", " tun", "wintun",
        "wireguard", "tailscale", "zerotier", "openvpn", "vpn", "anyconnect", "fortinet", "hamachi", "docker",
        "npcap", "loopback", "bluetooth", "pangp", "globalprotect", "nordlynx", "pseudo", "teredo", "isatap",
    ];

    /// <summary>
    /// Candidate addresses, best first: physical adapters before virtual/VPN ones, adapters with a gateway before
    /// those without, private ranges before public ones, the default-route address before others, Ethernet and
    /// Wi-Fi before other kinds. Empty when the PC has no usable IPv4 address.
    /// </summary>
    public static IReadOnlyList<LanInterfaceInfo> GetCandidates()
    {
        var raw = new List<LanInterfaceInfo>();
        IPAddress? defaultRoute = FindDefaultRouteAddress();
        NetworkInterface[] adapters;
        try
        {
            adapters = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return [];
        }

        foreach (var adapter in adapters)
        {
            try
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var properties = adapter.GetIPProperties();
                var hasGateway = false;
                foreach (var gateway in properties.GatewayAddresses)
                {
                    if (gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !gateway.Address.Equals(IPAddress.Any))
                    {
                        hasGateway = true;
                        break;
                    }
                }

                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) continue;
                    raw.Add(new LanInterfaceInfo
                    {
                        Address = address,
                        Name = adapter.Name,
                        Description = adapter.Description,
                        Kind = adapter.NetworkInterfaceType switch
                        {
                            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
                                NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or
                                NetworkInterfaceType.Ethernet3Megabit => LanInterfaceKind.Ethernet,
                            NetworkInterfaceType.Wireless80211 => LanInterfaceKind.WiFi,
                            _ => LanInterfaceKind.Other,
                        },
                        PrefixLength = unicast.PrefixLength,
                        HasGateway = hasGateway,
                        IsPrivateRange = IsPrivate(address),
                        IsLinkLocal = IsLinkLocal(address),
                        IsLikelyVirtual = LooksVirtual(adapter.Name, adapter.Description),
                        IsDefaultRoute = defaultRoute is not null && defaultRoute.Equals(address),
                    });
                }
            }
            catch (NetworkInformationException)
            {
                // An adapter that vanished while we were reading it is simply not a candidate.
            }
        }

        return Rank(raw);
    }

    /// <summary>Orders candidates as described on <see cref="GetCandidates"/>. Pure; exposed for tests.</summary>
    internal static IReadOnlyList<LanInterfaceInfo> Rank(IEnumerable<LanInterfaceInfo> candidates) =>
        candidates
            .OrderBy(c => c.IsLikelyVirtual)
            .ThenBy(c => c.IsLinkLocal)
            .ThenByDescending(c => c.HasGateway)
            .ThenByDescending(c => c.IsPrivateRange)
            .ThenByDescending(c => c.IsDefaultRoute)
            .ThenBy(c => (int)c.Kind)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Address.ToString(), StringComparer.Ordinal)
            .ToList();

    /// <summary>True for the RFC 1918 ranges 10/8, 172.16/12 and 192.168/16.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        Span<byte> b = stackalloc byte[4];
        if (!address.TryWriteBytes(b, out _)) return false;
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    internal static bool IsLinkLocal(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        Span<byte> b = stackalloc byte[4];
        return address.TryWriteBytes(b, out _) && b[0] == 169 && b[1] == 254;
    }

    /// <summary>Heuristic on adapter name and description; false negatives only cost ranking quality.</summary>
    internal static bool LooksVirtual(string name, string description)
    {
        foreach (var marker in VirtualMarkers)
        {
            if (name.Contains(marker, StringComparison.OrdinalIgnoreCase) ||
                description.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>True when <paramref name="address"/> is currently assigned to an adapter that is up.</summary>
    internal static bool IsAssigned(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                    if (unicast.Address.Equals(address)) return true;
            }
            return false;
        }
        catch (NetworkInformationException)
        {
            // Cannot tell: do not tear a working listener down on a failed query.
            return true;
        }
    }

    /// <summary>
    /// The source address the OS would pick for internet traffic. Connecting a UDP socket only selects a route;
    /// no packet is sent. 203.0.113.1 is a documentation address (TEST-NET-3).
    /// </summary>
    private static IPAddress? FindDefaultRouteAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(new IPEndPoint(new IPAddress([203, 0, 113, 1]), 9));
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}
