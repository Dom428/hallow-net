// Hallow Net 1.5 - the public target on networks without real IPv4: when the active adapter only reaches the internet over IPv6 (no
// IPv4 route, no usable IPv4 address, or only a carrier-grade NAT address - 100.64.0.0/10, or DS-Lite's 192.0.0.0/29), the default
// public target 1.1.1.1 is swapped for Cloudflare's IPv6 address 2606:4700:4700::1111, so ping goes the way your traffic really goes.
// Only while the public target is the default and "Use IPv6 when this network only has IPv6" is on (Settings > Ping targets); an address
// you typed yourself is never changed. Pure decisions from the adapter's addresses / gateways and two routing lookups - the tests use
// made-up addresses; nothing is sent to decide.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace HallowNet
{
    public class PublicChoice
    {
        public bool V6;          // ping the IPv6 public target instead of 1.1.1.1
        public string Why;       // plain words for Settings / the Ping page (null when IPv4 is fine)
    }

    public static class PublicPick
    {
        public const string V4 = "1.1.1.1", V6 = "2606:4700:4700::1111";
        public static readonly IPAddress V4Ip = IPAddress.Parse(V4), V6Ip = IPAddress.Parse(V6);

        // 100.64.0.0/10 (RFC 6598, carrier-grade NAT) and 192.0.0.0/29 (DS-Lite / 464XLAT's IPv4 stub, RFC 6333 / 7335)
        public static bool IsCgnat(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return (b[0] == 100 && (b[1] & 0xC0) == 64) || (b[0] == 192 && b[1] == 0 && b[2] == 0 && b[3] < 8);
        }
        static bool LinkLocal4(IPAddress a) { var b = a.GetAddressBytes(); return b[0] == 169 && b[1] == 254; }
        static bool Unspecified(IPAddress a) { return a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.Equals(IPAddress.None); }

        // an IPv4 address that can reach the internet on its own (not loopback, link-local, CGNAT or empty)
        public static bool UsableV4(IPAddress a)
        {
            return a != null && a.AddressFamily == AddressFamily.InterNetwork && !Unspecified(a) && !IPAddress.IsLoopback(a) && !LinkLocal4(a) && !IsCgnat(a);
        }
        // a native global IPv6 address: 2000::/3, but not Teredo (2001::/32) or 6to4 (2002::/16) - those ride on IPv4
        public static bool GlobalV6(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetworkV6 || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6Multicast || IPAddress.IsLoopback(a)) return false;
            var b = a.GetAddressBytes();
            if ((b[0] & 0xE0) != 0x20) return false;
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0) return false;   // Teredo
            if (b[0] == 0x20 && b[1] == 0x02) return false;                              // 6to4
            return true;
        }

        // addresses / gateways: the active adapter's; v4Route / v6Route: whether Windows' routing table sends 1.1.1.1 / the IPv6 target out
        // of this adapter (GetBestInterface / GetBestInterfaceEx - a lookup, no packet)
        public static PublicChoice Decide(IEnumerable<IPAddress> addresses, IEnumerable<IPAddress> gateways, bool v4Route, bool v6Route)
        {
            var ad = (addresses ?? new IPAddress[0]).Where(x => x != null).ToList();
            var gw = (gateways ?? new IPAddress[0]).Where(x => x != null).ToList();
            bool v6 = v6Route && ad.Any(GlobalV6) && gw.Any(g => g.AddressFamily == AddressFamily.InterNetworkV6 && !Unspecified(g));
            if (!v6) return new PublicChoice();
            var v4s = ad.Where(x => x.AddressFamily == AddressFamily.InterNetwork && !Unspecified(x)).ToList();
            bool gw4 = gw.Any(g => g.AddressFamily == AddressFamily.InterNetwork && !Unspecified(g));
            if (!v4Route) return new PublicChoice { V6 = true, Why = "This network has no IPv4 route to the internet, only IPv6" };
            if (!gw4 || v4s.Count == 0) return new PublicChoice { V6 = true, Why = "This network has no IPv4 gateway or address of its own, only IPv6" };
            if (v4s.Any(UsableV4)) return new PublicChoice();
            if (v4s.Any(IsCgnat)) return new PublicChoice { V6 = true, Why = "Your IPv4 address is a shared carrier-grade NAT one (100.64.x.x), so IPv6 is the direct way out" };
            return new PublicChoice { V6 = true, Why = "This network has no usable IPv4 address (only a self-assigned one), only IPv6" };
        }

        // the address actually pinged: the user's target, or the IPv6 one when the default is on and the network only has IPv6
        public static IPAddress Target(string configured, bool autoV6Allowed, PublicChoice choice)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(configured ?? "", out ip)) return null;
            if (autoV6Allowed && ip.Equals(V4Ip) && choice != null && choice.V6) return V6Ip;
            return ip;
        }
    }
}
