using System.Net;
using System.Net.Sockets;

namespace GitHubAccelerator.Core.Infrastructure;

public static class IpAddressFilter
{
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127
                || b[0] >= 224
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 198 && b[1] is 18 or 19));
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast)
            {
                return false;
            }

            if (ip.IsIPv4MappedToIPv6)
            {
                return IsPublic(ip.MapToIPv4());
            }

            var b = ip.GetAddressBytes();
            return (b[0] & 0xFE) != 0xFC;
        }

        return false;
    }
}
