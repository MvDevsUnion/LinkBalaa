namespace LinkBalaa.Web.Configuration;

public sealed class LinkBalaaOptions
{
    public const string SectionName = "LinkBalaa";

    /// <summary>Raw URL of the whitelist in the public GitHub repo.</summary>
    public string WhitelistUrl { get; set; } = string.Empty;

    /// <summary>How often the whitelist is pulled, in hours.</summary>
    public int RefreshHours { get; set; } = 24;

    /// <summary>
    /// Whitelist file under wwwroot. Read at startup and rewritten in place after a
    /// successful refresh, so there is no dependency on a hosted list.
    /// </summary>
    public string WhitelistFile { get; set; } = "whitelist.txt";

    public string DatabasePath { get; set; } = "data/linkbalaa.db";

    public int CacheHours { get; set; } = 24;

    public int UnknownCacheMinutes { get; set; } = 60;

    public int MaxHops { get; set; } = 8;

    public int PerHopTimeoutSeconds { get; set; } = 5;

    public int TotalTimeoutSeconds { get; set; } = 15;

    public int MaxConcurrentChecks { get; set; } = 20;

    public int PermitPerMinute { get; set; } = 10;

    /// <summary>
    /// Trust X-Forwarded-For. Only enable when the app is behind a proxy you control,
    /// otherwise clients can spoof their address and bypass rate limiting.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; }

    public string[] AllowedOrigins { get; set; } = Array.Empty<string>();

    public int MaxWhitelistBytes { get; set; } = 2 * 1024 * 1024;
}
