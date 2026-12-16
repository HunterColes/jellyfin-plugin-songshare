using System.Net;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.SongShare;

/// <summary>
/// Second lock behind the reverse proxy: a request passes only if the peer and every address a proxy
/// reported are private. Forwarding headers can be forged, but here they can only cause a refusal.
/// </summary>
public static class PrivateNetwork
{
    private static readonly string[] ForwardHeaders = ["X-Forwarded-For", "X-Real-IP", "CF-Connecting-IP", "True-Client-IP"];

    private static readonly IPNetwork[] Ranges =
    [
        IPNetwork.Parse("127.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("100.64.0.0/10"), // Tailscale
        IPNetwork.Parse("::1/128"), IPNetwork.Parse("fc00::/7"), IPNetwork.Parse("fe80::/10"),
    ];

    public static bool Allows(HttpRequest request) =>
        IsPrivate(request.HttpContext.Connection.RemoteIpAddress)
        && !request.Headers.ContainsKey("Tailscale-Funnel-Request")
        && ForwardHeaders
            .SelectMany(name => request.Headers[name])
            .SelectMany(value => (value ?? string.Empty).Split(','))
            .All(hop => TryParseHop(hop.Trim(), out var ip) && IsPrivate(ip));

    public static bool IsPrivate(IPAddress? ip)
    {
        if (ip is null)
        {
            return false;
        }

        var address = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        return Ranges.Any(range => range.Contains(address));
    }

    private static bool TryParseHop(string hop, out IPAddress? ip)
    {
        ip = IPEndPoint.TryParse(hop, out var endpoint) ? endpoint.Address : null;
        return ip is not null;
    }
}
