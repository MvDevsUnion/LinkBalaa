using LinkBalaa.Web.Configuration;
using LinkBalaa.Web.Domain;
using LinkBalaa.Web.Whitelist;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LinkBalaa.Tests;

public class LinkCheckerTests
{
    private const string Input = "https://bit.ly/example";

    private static LinkChecker Build(IUrlFetcher fetcher, ICheckStore store, WhitelistStore whitelist) =>
        new(
            fetcher,
            store,
            whitelist,
            Options.Create(new LinkBalaaOptions()),
            NullLogger<LinkChecker>.Instance);

    private static WhitelistStore Whitelist(params string[] entries)
    {
        var store = new WhitelistStore();
        store.Replace(WhitelistMatcher.Parse(entries, new List<string>()), "test");
        return store;
    }

    [Fact]
    public async Task Short_link_ending_on_allowed_domain_is_safe()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(
            FetchStatus.Completed,
            new Uri("https://example.com/promo"),
            null));

        var result = await Build(fetcher, new MemoryStore(), Whitelist("example.com"))
            .CheckAsync(Input, CancellationToken.None);

        Assert.Equal(Verdict.Safe, result.Verdict);
        Assert.Equal("example.com", result.FinalHost);
        Assert.Equal("https://example.com/promo", result.FinalUrl);
        Assert.Null(result.Reason);
        Assert.False(result.Cached);
    }

    [Fact]
    public async Task Short_link_ending_off_list_is_unsafe_and_reports_destination()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(
            FetchStatus.Completed,
            new Uri("https://evil.example.net/payload"),
            null));

        var result = await Build(fetcher, new MemoryStore(), Whitelist("example.com"))
            .CheckAsync(Input, CancellationToken.None);

        Assert.Equal(Verdict.Unsafe, result.Verdict);
        Assert.Equal(Reasons.DestinationNotAllowed, result.Reason);
        Assert.Equal("https://evil.example.net/payload", result.FinalUrl);
    }

    [Fact]
    public async Task Wildcard_subdomain_is_allowed()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(
            FetchStatus.Completed,
            new Uri("https://a.b.example.com/x"),
            null));

        var result = await Build(fetcher, new MemoryStore(), Whitelist("*.example.com"))
            .CheckAsync(Input, CancellationToken.None);

        Assert.Equal(Verdict.Safe, result.Verdict);
        Assert.Equal("a.b.example.com", result.FinalHost);
    }

    [Fact]
    public async Task Network_failure_is_unknown_not_unsafe()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(FetchStatus.Failed, null, Reasons.Timeout));

        var result = await Build(fetcher, new MemoryStore(), Whitelist("example.com"))
            .CheckAsync(Input, CancellationToken.None);

        Assert.Equal(Verdict.Unknown, result.Verdict);
        Assert.Equal(Reasons.Timeout, result.Reason);
        Assert.Null(result.FinalUrl);
    }

    [Fact]
    public async Task Invalid_input_never_reaches_the_network()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(FetchStatus.Completed, new Uri("https://example.com/"), null));

        var result = await Build(fetcher, new MemoryStore(), Whitelist("example.com"))
            .CheckAsync("javascript:alert(1)", CancellationToken.None);

        Assert.Equal(Verdict.Unsafe, result.Verdict);
        Assert.Equal(Reasons.InvalidUrl, result.Reason);
        Assert.Equal(0, fetcher.Calls);
    }

    [Fact]
    public async Task Repeated_input_is_served_from_cache_with_one_fetch()
    {
        var fetcher = new FakeFetcher(new FetchOutcome(
            FetchStatus.Completed,
            new Uri("https://example.com/"),
            null));
        var checker = Build(fetcher, new MemoryStore(), Whitelist("example.com"));

        var first = await checker.CheckAsync(Input, CancellationToken.None);
        var second = await checker.CheckAsync(Input, CancellationToken.None);

        Assert.Equal(1, fetcher.Calls);
        Assert.False(first.Cached);
        Assert.True(second.Cached);
        Assert.Equal(first.Verdict, second.Verdict);
        Assert.Equal(Input, second.Input);
    }

    [Fact]
    public async Task Concurrent_identical_checks_share_one_fetch()
    {
        var fetcher = new SlowFetcher(new FetchOutcome(
            FetchStatus.Completed,
            new Uri("https://example.com/"),
            null));
        var checker = Build(fetcher, new MemoryStore(), Whitelist("example.com"));

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => checker.CheckAsync(Input, CancellationToken.None)));

        Assert.Equal(1, fetcher.Calls);
        Assert.All(results, r => Assert.Equal(Verdict.Safe, r.Verdict));
    }

    private sealed class FakeFetcher(FetchOutcome outcome) : IUrlFetcher
    {
        public int Calls { get; private set; }

        public Task<FetchOutcome> FollowAsync(Uri start, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(outcome);
        }
    }

    private sealed class SlowFetcher(FetchOutcome outcome) : IUrlFetcher
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public async Task<FetchOutcome> FollowAsync(Uri start, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(20, cancellationToken);
            return outcome;
        }
    }

    private sealed class MemoryStore : ICheckStore
    {
        private readonly Dictionary<string, (CheckResult Result, long ExpiresAt, long Stamp)> _items = new();

        public Task<CheckResult?> GetFreshAsync(
            string urlHash,
            long whitelistStamp,
            long nowUnix,
            CancellationToken cancellationToken)
        {
            if (_items.TryGetValue(urlHash, out var entry)
                && entry.Stamp == whitelistStamp
                && entry.ExpiresAt > nowUnix)
            {
                return Task.FromResult<CheckResult?>(entry.Result with { Cached = true, Input = string.Empty });
            }

            return Task.FromResult<CheckResult?>(null);
        }

        public Task UpsertAsync(
            string urlHash,
            string inputHost,
            CheckResult result,
            long whitelistStamp,
            long expiresAtUnix,
            CancellationToken cancellationToken)
        {
            _items[urlHash] = (result, expiresAtUnix, whitelistStamp);
            return Task.CompletedTask;
        }
    }
}
