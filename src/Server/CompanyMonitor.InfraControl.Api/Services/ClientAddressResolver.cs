using System.Net;
using System.Net.Sockets;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class ClientAddressResolver
{
    public static void Validate(bool trustHeaders, IReadOnlyCollection<string> trustedProxyCidrs)
    {
        if (trustHeaders && trustedProxyCidrs.Count == 0)
            throw new InvalidOperationException("Proxy:TrustClientIpHeaders=true requires at least one Proxy:TrustedProxyCidrs entry.");
        foreach (var cidr in trustedProxyCidrs)
            if (!TryParseCidr(cidr, out _, out _))
                throw new InvalidOperationException($"Invalid trusted proxy CIDR: {cidr}");
    }

    public static string Resolve(HttpContext http, bool trustHeaders, IReadOnlyCollection<string> trustedProxyCidrs)
    {
        var peer = Normalize(http.Connection.RemoteIpAddress);
        if (trustHeaders && peer is not null && trustedProxyCidrs.Any(cidr => Contains(cidr, peer)))
        {
            var real = http.Request.Headers["X-Real-IP"].FirstOrDefault();
            if (IPAddress.TryParse(real, out var rip)) return Normalize(rip)?.ToString() ?? rip.ToString();

            var forwarded = http.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(forwarded))
            {
                var chain = forwarded.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                for (var i = chain.Length - 1; i >= 0; i--)
                    if (IPAddress.TryParse(chain[i], out var fip)) return Normalize(fip)?.ToString() ?? fip.ToString();
            }
        }
        return peer?.ToString() ?? "unknown";
    }

    static bool Contains(string cidr, IPAddress address)
    {
        if (!TryParseCidr(cidr, out var network, out var prefix)) return false;
        address = Normalize(address)!;
        network = Normalize(network)!;
        if (address.AddressFamily != network.AddressFamily) return false;
        var a = address.GetAddressBytes();
        var n = network.GetAddressBytes();
        var whole = prefix / 8;
        var remainder = prefix % 8;
        for (var i = 0; i < whole; i++) if (a[i] != n[i]) return false;
        if (remainder == 0) return true;
        var mask = (byte)(0xFF << (8 - remainder));
        return (a[whole] & mask) == (n[whole] & mask);
    }

    static bool TryParseCidr(string value, out IPAddress network, out int prefix)
    {
        network = IPAddress.None; prefix = 0;
        var parts = value.Split('/', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var parsed) || !int.TryParse(parts[1], out prefix)) return false;
        network = Normalize(parsed)!;
        var max = network.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        return prefix >= 0 && prefix <= max;
    }

    static IPAddress? Normalize(IPAddress? address) => address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address;
}
