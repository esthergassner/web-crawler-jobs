using System.Net;
using System.Net.Sockets;

namespace Crawler.Infrastructure.Fetching;

/// <summary>Recognizes addresses that aren't on the public internet, such as this computer or an office network.</summary>
public static class PrivateNetworks
{
    private static readonly IPNetwork[] PrivateRanges =
    [
        IPNetwork.Parse("0.0.0.0/8"),      // this computer
        IPNetwork.Parse("10.0.0.0/8"),     // private networks
        IPNetwork.Parse("100.64.0.0/10"),  // internet providers' internal networks
        IPNetwork.Parse("127.0.0.0/8"),    // this computer
        IPNetwork.Parse("169.254.0.0/16"), // local network, including cloud servers' settings
        IPNetwork.Parse("172.16.0.0/12"),  // private networks, including Docker's
        IPNetwork.Parse("192.0.0.0/24"),   // reserved
        IPNetwork.Parse("192.168.0.0/16"), // private networks
        IPNetwork.Parse("198.18.0.0/15"),  // network testing
        IPNetwork.Parse("224.0.0.0/3"),    // multicast and reserved
        IPNetwork.Parse("2002::/16"),      // IPv6 addresses that wrap an IPv4 address
    ];

    private static readonly IPNetwork PublicIPv6 = IPNetwork.Parse("2000::/3");

    public static bool Contains(IPAddress address)
    {
        // An IPv4 address can be written as IPv6, such as ::ffff:127.0.0.1.
        var actual = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return PrivateRanges.Any(range => range.Contains(actual))
            || (actual.AddressFamily == AddressFamily.InterNetworkV6 && !PublicIPv6.Contains(actual));
    }
}

public class PrivateAddressException() : Exception("The address is on a private or local network.");
