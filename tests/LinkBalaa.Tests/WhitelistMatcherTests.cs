using LinkBalaa.Web.Domain;

namespace LinkBalaa.Tests;

public class WhitelistMatcherTests
{
    private static WhitelistMatcher Build(params string[] entries) =>
        WhitelistMatcher.Parse(entries, new List<string>());

    [Fact]
    public void Exact_entry_does_not_match_subdomains()
    {
        var matcher = Build("example.com");
        Assert.True(matcher.IsAllowed("example.com"));
        Assert.False(matcher.IsAllowed("sub.example.com"));
    }

    [Fact]
    public void Wildcard_matches_apex_and_subdomains()
    {
        var matcher = Build("*.example.com");
        Assert.True(matcher.IsAllowed("example.com"));
        Assert.True(matcher.IsAllowed("a.example.com"));
        Assert.True(matcher.IsAllowed("a.b.example.com"));
        Assert.False(matcher.IsAllowed("notexample.com"));
    }

    [Theory]
    [InlineData("evil-example.com")]
    [InlineData("example.com.attacker.net")]
    [InlineData("attacker.net/example.com")]
    [InlineData("exampleXcom")]
    public void Prefix_and_suffix_tricks_are_rejected(string host)
    {
        var matcher = Build("example.com", "*.example.com");
        Assert.False(matcher.IsAllowed(host));
    }

    [Fact]
    public void Matching_is_case_insensitive_and_ignores_trailing_dot()
    {
        var matcher = Build("Example.COM");
        Assert.True(matcher.IsAllowed("EXAMPLE.com."));
        Assert.True(matcher.IsAllowed("example.com"));
    }

    [Fact]
    public void Idn_entries_match_unicode_and_punycode_hosts()
    {
        var matcher = Build("münchen.de");
        Assert.True(matcher.IsAllowed("münchen.de"));
        Assert.True(matcher.IsAllowed("xn--mnchen-3ya.de"));
    }

    [Fact]
    public void Comments_blanks_and_scheme_prefixes_are_tolerated()
    {
        var matcher = Build("# comment", "", "  https://example.com/  ", "*.example.org # inline");
        Assert.Equal(2, matcher.Count);
        Assert.True(matcher.IsAllowed("example.com"));
        Assert.True(matcher.IsAllowed("a.example.org"));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("not a domain")]
    [InlineData("example..com")]
    public void Invalid_entries_are_skipped_with_a_warning(string entry)
    {
        var warnings = new List<string>();
        var matcher = WhitelistMatcher.Parse(new[] { entry }, warnings);
        Assert.Equal(0, matcher.Count);
        Assert.Single(warnings);
    }
}
