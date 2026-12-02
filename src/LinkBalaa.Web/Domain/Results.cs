namespace LinkBalaa.Web.Domain;

public enum Verdict
{
    Safe,
    Unsafe,
    Unknown,
}

public static class Reasons
{
    public const string DestinationNotAllowed = "destination_not_allowed";
    public const string BlockedIp = "blocked_ip";
    public const string UnsupportedScheme = "unsupported_scheme";
    public const string InvalidUrl = "invalid_url";
    public const string DnsError = "dns_error";
    public const string Timeout = "timeout";
    public const string TlsError = "tls_error";
    public const string ConnectionRefused = "connection_refused";
    public const string TooManyRedirects = "too_many_redirects";
    public const string RedirectLoop = "redirect_loop";
    public const string FetchFailed = "fetch_failed";
}

public sealed record CheckResult(
    string Input,
    Verdict Verdict,
    string? FinalUrl,
    string? FinalHost,
    string? Reason,
    DateTimeOffset CheckedAt,
    bool Cached)
{
    public static string VerdictText(Verdict verdict) => verdict switch
    {
        Verdict.Safe => "safe",
        Verdict.Unsafe => "unsafe",
        _ => "unknown",
    };
}

public enum FetchStatus
{
    Completed,
    Failed,
}

public sealed record FetchOutcome(FetchStatus Status, Uri? FinalUri, string? Reason);

public interface IUrlFetcher
{
    Task<FetchOutcome> FollowAsync(Uri start, CancellationToken cancellationToken);
}

public interface ICheckStore
{
    Task<CheckResult?> GetFreshAsync(string urlHash, long whitelistStamp, long nowUnix, CancellationToken cancellationToken);

    Task UpsertAsync(
        string urlHash,
        string inputHost,
        CheckResult result,
        long whitelistStamp,
        long expiresAtUnix,
        CancellationToken cancellationToken);
}
