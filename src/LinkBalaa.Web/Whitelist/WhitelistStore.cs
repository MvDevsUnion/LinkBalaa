using LinkBalaa.Web.Domain;

namespace LinkBalaa.Web.Whitelist;

public sealed record WhitelistStatus(
    DateTimeOffset? RefreshedAt,
    int EntryCount,
    string Source,
    string? LastError,
    DateTimeOffset? LastAttemptAt)
{
    public long Stamp => RefreshedAt?.ToUnixTimeSeconds() ?? 0;
}

/// <summary>
/// Holds the current whitelist behind an atomic swap. Readers never see a half-loaded
/// list, and a failed refresh leaves the previous one in place.
/// </summary>
public sealed class WhitelistStore
{
    private sealed record Snapshot(WhitelistMatcher Matcher, WhitelistStatus Status);

    private Snapshot _snapshot = new(
        WhitelistMatcher.Empty,
        new WhitelistStatus(null, 0, "none", null, null));

    public WhitelistStatus Status => Volatile.Read(ref _snapshot).Status;

    public long Stamp => Volatile.Read(ref _snapshot).Status.Stamp;

    public bool IsAllowed(string? host) => Volatile.Read(ref _snapshot).Matcher.IsAllowed(host);

    public void Replace(WhitelistMatcher matcher, string source)
    {
        var now = DateTimeOffset.UtcNow;
        Volatile.Write(ref _snapshot, new Snapshot(
            matcher,
            new WhitelistStatus(now, matcher.Count, source, null, now)));
    }

    public void RecordAttempt()
    {
        var snapshot = Volatile.Read(ref _snapshot);
        Volatile.Write(ref _snapshot, snapshot with
        {
            Status = snapshot.Status with { LastAttemptAt = DateTimeOffset.UtcNow, LastError = null },
        });
    }

    public void RecordFailure(string error)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        Volatile.Write(ref _snapshot, snapshot with
        {
            Status = snapshot.Status with
            {
                LastAttemptAt = DateTimeOffset.UtcNow,
                LastError = error,
            },
        });
    }
}
