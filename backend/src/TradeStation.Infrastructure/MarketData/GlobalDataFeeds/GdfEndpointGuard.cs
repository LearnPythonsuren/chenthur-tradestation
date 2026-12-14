using System.Net;
using System.Net.Sockets;
using TradeStation.Application.MarketData;

namespace TradeStation.Infrastructure.MarketData.GlobalDataFeeds;

/// <summary>A vendor endpoint that passed <see cref="GdfEndpointGuard"/>, with the addresses it resolved to.</summary>
public sealed record GdfEndpoint(Uri Uri, IReadOnlyList<IPAddress> Addresses)
{
    public bool IsEncrypted => Uri.Scheme == "wss";
}

/// <summary>
/// Checks the endpoint a client typed before the worker connects to it. GlobalDataFeeds issues a host and port per
/// customer, so the address is client-supplied: without these checks a tenant could point the worker at the
/// platform's own database, cache or cloud metadata service (server-side request forgery).
/// The resolved addresses are returned so the connection is made to exactly the address that was checked
/// (no second DNS lookup that could answer differently).
/// </summary>
public static class GdfEndpointGuard
{
    public const int MaxLength = 200;

    /// <summary>Parses the endpoint without touching the network. Throws <see cref="ProviderException"/>.</summary>
    public static Uri Parse(string? value, bool requireEncrypted)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength || !Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            throw Invalid("Enter the WebSocket address GlobalDataFeeds gave you, for example wss://host.example:port.");
        }

        if (uri.Scheme is not ("ws" or "wss"))
        {
            throw Invalid("The address must start with ws:// or wss://.");
        }

        if (requireEncrypted && uri.Scheme != "wss")
        {
            throw Invalid("This installation accepts only encrypted wss:// addresses.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            // The key goes in the authentication message, never in the address, where it would end up in logs.
            throw Invalid("The address must not contain a user name, password, query string or fragment.");
        }

        if (uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
        {
            throw Invalid("The address has no valid host name.");
        }

        return uri;
    }

    /// <summary>Resolves the host and refuses non-public addresses unless the operator allows them.</summary>
    public static async Task<GdfEndpoint> ResolveAsync(Uri uri, bool allowPrivateNetwork, CancellationToken ct)
    {
        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, ct);
            }
            catch (SocketException)
            {
                throw new ProviderException(ProviderErrorCodes.NetworkError, "The GlobalDataFeeds host name could not be resolved.", isRetryable: true);
            }
        }

        if (addresses.Length == 0)
        {
            throw new ProviderException(ProviderErrorCodes.NetworkError, "The GlobalDataFeeds host name could not be resolved.", isRetryable: true);
        }

        // Every answer must be public: a name that resolves to one public and one private address is refused.
        if (!allowPrivateNetwork && addresses.Any(a => !IsPublic(a)))
        {
            throw Invalid("The address points to a private, loopback or reserved network. Use the public address GlobalDataFeeds gave you.");
        }

        return new GdfEndpoint(uri, addresses.Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).Distinct().ToList());
    }

    /// <summary>True for globally routable unicast addresses.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0                                     // "this" network
                || b[0] == 10                                       // private
                || b[0] == 127                                      // loopback
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)       // carrier-grade NAT
                || (b[0] == 169 && b[1] == 254)                     // link-local, cloud metadata
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)        // private
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)          // IETF protocol assignments
                || (b[0] == 192 && b[1] == 0 && b[2] == 2)          // documentation
                || (b[0] == 192 && b[1] == 168)                     // private
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))      // benchmarking
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)       // documentation
                || (b[0] == 203 && b[1] == 0 && b[2] == 113)        // documentation
                || b[0] >= 224);                                    // multicast, reserved, broadcast
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6Loopback)
                || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal
                || address.IsIPv6Teredo || address.IsIPv4MappedToIPv6)
            {
                return false;
            }

            var b = address.GetAddressBytes();
            var isDocumentation = b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8;
            var isNat64 = b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b;
            var isSixToFour = b[0] == 0x20 && b[1] == 0x02;
            return (b[0] & 0xe0) == 0x20 && !isDocumentation && !isNat64 && !isSixToFour; // global unicast is 2000::/3
        }

        return false;
    }

    private static ProviderException Invalid(string message) =>
        new(ProviderErrorCodes.InvalidConfiguration, message, isRetryable: false);
}
