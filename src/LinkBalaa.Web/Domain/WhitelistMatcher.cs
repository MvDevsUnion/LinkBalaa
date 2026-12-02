using System.Globalization;

namespace LinkBalaa.Web.Domain;

/// <summary>
/// Host-only matching. Entries are domains; <c>example.com</c> matches exactly,
/// <c>*.example.com</c> matches the apex and any subdomain. Paths are not considered.
/// </summary>
public sealed class WhitelistMatcher
{
    private static readonly IdnMapping Idn = new();

    private readonly HashSet<string> _exact;
    private readonly HashSet<string> _wildcards;

    public static readonly WhitelistMatcher Empty = new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private WhitelistMatcher(HashSet<string> exact, HashSet<string> wildcards)
    {
        _exact = exact;
        _wildcards = wildcards;
    }

    public int Count => _exact.Count + _wildcards.Count;

    public static WhitelistMatcher Parse(IEnumerable<string> lines, ICollection<string> warnings)
    {
        var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var wildcards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in lines)
        {
            var line = raw;

            var comment = line.IndexOf('#');
            if (comment >= 0)
            {
                line = line[..comment];
            }

            line = line.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (!TryNormalize(line, out var host, out var wildcard, out var error))
            {
                warnings.Add($"skipped '{line}': {error}");
                continue;
            }

            (wildcard ? wildcards : exact).Add(host);
        }

        return new WhitelistMatcher(exact, wildcards);
    }

    private static bool TryNormalize(string value, out string host, out bool wildcard, out string error)
    {
        host = string.Empty;
        wildcard = false;
        error = string.Empty;

        var v = value.Trim();

        if (v.StartsWith("*.", StringComparison.Ordinal))
        {
            wildcard = true;
            v = v[2..];
        }

        var scheme = v.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            v = v[(scheme + 3)..];
        }

        var slash = v.IndexOf('/');
        if (slash >= 0)
        {
            v = v[..slash];
        }

        var colon = v.LastIndexOf(':');
        if (colon >= 0)
        {
            v = v[..colon];
        }

        v = v.Trim().TrimEnd('.').ToLowerInvariant();

        if (v.Length == 0)
        {
            error = "empty";
            return false;
        }

        if (v.Any(char.IsWhiteSpace) || v.Any(c => c == '/'))
        {
            error = "invalid characters";
            return false;
        }

        if (!v.Contains('.'))
        {
            error = "not a domain";
            return false;
        }

        if (v.Split('.').Any(label => label.Length == 0))
        {
            error = "empty label";
            return false;
        }

        try
        {
            v = Idn.GetAscii(v).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            error = "invalid idn";
            return false;
        }

        host = v;
        return true;
    }

    public bool IsAllowed(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var current = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (current.Length == 0)
        {
            return false;
        }

        try
        {
            current = Idn.GetAscii(current).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (_exact.Contains(current))
        {
            return true;
        }

        // Walk up the labels: a.b.example.com -> b.example.com -> example.com
        while (true)
        {
            if (_wildcards.Contains(current))
            {
                return true;
            }

            var dot = current.IndexOf('.');
            if (dot < 0)
            {
                return false;
            }

            current = current[(dot + 1)..];
        }
    }
}
