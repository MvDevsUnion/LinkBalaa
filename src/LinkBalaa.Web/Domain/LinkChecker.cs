using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LinkBalaa.Web.Configuration;
using LinkBalaa.Web.Whitelist;
using Microsoft.Extensions.Options;

namespace LinkBalaa.Web.Domain;

/// <summary>
/// Orchestrates a single check: canonicalize, consult the cache, resolve duplicate
/// in-flight work, walk the redirects, then match the final host.
/// </summary>
public sealed class LinkChecker
{
    private readonly IUrlFetcher _fetcher;
    private readonly ICheckStore _store;
    private readonly WhitelistStore _whitelist;
    private readonly LinkBalaaOptions _options;
    private readonly ILogger<LinkChecker> _logger;
    private readonly SemaphoreSlim _outboundGate;
    private readonly ConcurrentDictionary<string, Lazy<Task<CheckResult>>> _inFlight = new(StringComparer.Ordinal);

    public LinkChecker(
        IUrlFetcher fetcher,
        ICheckStore store,
        WhitelistStore whitelist,
        IOptions<LinkBalaaOptions> options,
        ILogger<LinkChecker> logger)
    {
        _fetcher = fetcher;
        _store = store;
        _whitelist = whitelist;
        _options = options.Value;
        _logger = logger;
        _outboundGate = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentChecks));
    }

    public async Task<CheckResult> CheckAsync(string? input, CancellationToken cancellationToken)
    {
        if (!UrlCanonicalizer.TryCanonicalize(input, out var uri, out _))
        {
            return new CheckResult(
                input?.Trim() ?? string.Empty,
                Verdict.Unsafe,
                null,
                null,
                Reasons.InvalidUrl,
                DateTimeOffset.UtcNow,
                false);
        }

        var canonical = uri.AbsoluteUri;
        var hash = Hash(canonical);
        var stamp = _whitelist.Stamp;

        var cached = await _store.GetFreshAsync(
            hash,
            stamp,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            cancellationToken);

        if (cached is not null)
        {
            return cached with { Input = canonical };
        }

        var lazy = _inFlight.GetOrAdd(
            hash,
            _ => new Lazy<Task<CheckResult>>(
                () => RunAsync(hash, uri, canonical, stamp),
                LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return await lazy.Value;
        }
        finally
        {
            if (_inFlight.TryGetValue(hash, out var current) && ReferenceEquals(current, lazy))
            {
                _inFlight.TryRemove(hash, out _);
            }
        }
    }

    private async Task<CheckResult> RunAsync(string hash, Uri uri, string canonical, long stamp)
    {
        await _outboundGate.WaitAsync();
        try
        {
            var outcome = await _fetcher.FollowAsync(uri, CancellationToken.None);

            CheckResult result;
            if (outcome.Status == FetchStatus.Completed && outcome.FinalUri is not null)
            {
                var host = outcome.FinalUri.IdnHost.TrimEnd('.').ToLowerInvariant();
                var allowed = _whitelist.IsAllowed(host);

                result = new CheckResult(
                    canonical,
                    allowed ? Verdict.Safe : Verdict.Unsafe,
                    outcome.FinalUri.ToString(),
                    host,
                    allowed ? null : Reasons.DestinationNotAllowed,
                    DateTimeOffset.UtcNow,
                    false);
            }
            else
            {
                result = new CheckResult(
                    canonical,
                    Verdict.Unknown,
                    null,
                    null,
                    outcome.Reason ?? Reasons.FetchFailed,
                    DateTimeOffset.UtcNow,
                    false);
            }

            var ttl = result.Verdict == Verdict.Unknown
                ? TimeSpan.FromMinutes(Math.Max(1, _options.UnknownCacheMinutes))
                : TimeSpan.FromHours(Math.Max(1, _options.CacheHours));

            try
            {
                await _store.UpsertAsync(
                    hash,
                    uri.IdnHost,
                    result,
                    stamp,
                    result.CheckedAt.Add(ttl).ToUnixTimeSeconds(),
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not cache check result");
            }

            return result;
        }
        finally
        {
            _outboundGate.Release();
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
