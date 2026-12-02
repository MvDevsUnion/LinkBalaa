using System.Net;
using System.Net.Sockets;

namespace LinkBalaa.Web.Domain;

/// <summary>
/// The address blocklist for the outbound fetcher. Any address this returns true for
/// must never be connected to, on any redirect hop.
/// </summary>
public static class SsrfGuard
{
    public static bool IsBlocked(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsBlockedV4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsBlockedV6(address.GetAddressBytes()),
            _ => true,
        };
    }

    private static bool IsBlockedV4(byte[] b)
    {
        var value = (uint)b[0] << 24 | (uint)b[1] << 16 | (uint)b[2] << 8 | b[3];

        return InRange(value, 0x00000000, 8)     // 0.0.0.0/8
            || InRange(value, 0x0A000000, 8)     // 10.0.0.0/8
            || InRange(value, 0x64400000, 10)    // 100.64.0.0/10 (CGNAT)
            || InRange(value, 0x7F000000, 8)     // 127.0.0.0/8
            || InRange(value, 0xA9FE0000, 16)    // 169.254.0.0/16 (link-local, metadata)
            || InRange(value, 0xAC100000, 12)    // 172.16.0.0/12
            || InRange(value, 0xC0000000, 24)    // 192.0.0.0/24
            || InRange(value, 0xC0000200, 24)    // 192.0.2.0/24 (documentation)
            || InRange(value, 0xC0A80000, 16)    // 192.168.0.0/16
            || InRange(value, 0xC6120000, 15)    // 198.18.0.0/15 (benchmark)
            || InRange(value, 0xC6336400, 24)    // 198.51.100.0/24 (documentation)
            || InRange(value, 0xCB007100, 24)    // 203.0.113.0/24 (documentation)
            || InRange(value, 0xE0000000, 4)     // 224.0.0.0/4 (multicast)
            || InRange(value, 0xF0000000, 4);    // 240.0.0.0/4 (reserved, broadcast)
    }

    private static bool InRange(uint value, uint network, int prefix)
    {
        var mask = prefix == 0 ? 0u : 0xFFFFFFFFu << (32 - prefix);
        return (value & mask) == network;
    }

    private static bool IsBlockedV6(byte[] b)
    {
        // :: and ::1
        if (IsZero(b, 0, 15) && b[15] <= 1)
        {
            return true;
        }

        // IPv4-compatible ::/96
        if (IsZero(b, 0, 12))
        {
            return IsBlockedV4(b[12..]);
        }

        // NAT64 64:ff9b::/96
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && IsZero(b, 4, 8))
        {
            return IsBlockedV4(b[12..]);
        }

        // 6to4 2002::/16 embeds an IPv4 address
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            return IsBlockedV4(b[2..6]);
        }

        // Unique local fc00::/7
        if ((b[0] & 0xFE) == 0xFC)
        {
            return true;
        }

        // Link local fe80::/10
        if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)
        {
            return true;
        }

        // Multicast ff00::/8
        if (b[0] == 0xFF)
        {
            return true;
        }

        // Documentation 2001:db8::/32
        return b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8;
    }

    private static bool IsZero(byte[] buffer, int start, int count)
    {
        for (var i = start; i < start + count; i++)
        {
            if (buffer[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}
