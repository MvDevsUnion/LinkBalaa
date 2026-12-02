using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LinkBalaa.Web.Domain;

/// <summary>
/// Turns user input into a safe, canonical http(s) URI. Everything downstream relies on
/// this having rejected the nasty shapes: non-http schemes, credentials, IP literals,
/// odd ports and absurd lengths.
/// </summary>
public static class UrlCanonicalizer
{
    public const int MaxLength = 2048;

    private static readonly Regex SchemePrefix = new("^[a-zA-Z][a-zA-Z0-9+.\\-]*:", RegexOptions.Compiled);

    public static bool TryCanonicalize(string? raw, out Uri uri, out string? error)
    {
        uri = null!;
        error = null;

        var input = raw?.Trim() ?? string.Empty;
        if (input.Length == 0)
        {
            error = "empty";
            return false;
        }

        if (input.Length > MaxLength)
        {
            error = "too_long";
            return false;
        }

        // A bare "example.com/path" is a common paste. Accept it as https, but only when
        // it does not already declare a scheme.
        if (SchemePrefix.IsMatch(input))
        {
            if (!input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                error = "unsupported_scheme";
                return false;
            }
        }
        else
        {
            input = "https://" + input;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var parsed))
        {
            error = "malformed";
            return false;
        }

        if (parsed.Scheme is not ("http" or "https"))
        {
            error = "unsupported_scheme";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "userinfo";
            return false;
        }

        if (!IsUsableHost(parsed))
        {
            error = "ip_literal";
            return false;
        }

        if (parsed.Port != 80 && parsed.Port != 443)
        {
            error = "port";
            return false;
        }

        var host = parsed.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0)
        {
            error = "empty_host";
            return false;
        }

        var canonical = new StringBuilder(parsed.Scheme.Length + host.Length + parsed.PathAndQuery.Length + 8)
            .Append(parsed.Scheme)
            .Append("://")
            .Append(host);

        if (!parsed.IsDefaultPort)
        {
            canonical.Append(':').Append(parsed.Port);
        }

        canonical.Append(string.IsNullOrEmpty(parsed.PathAndQuery) ? "/" : parsed.PathAndQuery);

        if (!Uri.TryCreate(canonical.ToString(), UriKind.Absolute, out var final))
        {
            error = "malformed";
            return false;
        }

        uri = final;
        return true;
    }

    private static bool IsUsableHost(Uri uri)
    {
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return false;
        }

        // Uri can leave a numeric-looking host that is still an address literal.
        return !IPAddress.TryParse(uri.IdnHost, out _);
    }
}
