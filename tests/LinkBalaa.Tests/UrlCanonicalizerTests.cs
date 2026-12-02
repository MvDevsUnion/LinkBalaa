using LinkBalaa.Web.Domain;

namespace LinkBalaa.Tests;

public class UrlCanonicalizerTests
{
    [Theory]
    [InlineData("https://example.com/promo")]
    [InlineData("http://example.com")]
    [InlineData("example.com")]
    [InlineData("Example.COM/Path?q=1")]
    public void Accepts_http_and_https(string input)
    {
        Assert.True(UrlCanonicalizer.TryCanonicalize(input, out var uri, out var error), error);
        Assert.True(uri.Scheme is "http" or "https");
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/x")]
    [InlineData("data:text/html,hi")]
    [InlineData("mailto:someone@example.com")]
    public void Rejects_non_http_schemes(string input)
    {
        Assert.False(UrlCanonicalizer.TryCanonicalize(input, out _, out var error));
        Assert.Equal("unsupported_scheme", error);
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://[::1]/")]
    [InlineData("https://10.0.0.1/")]
    public void Rejects_ip_literals(string input)
    {
        Assert.False(UrlCanonicalizer.TryCanonicalize(input, out _, out var error));
        Assert.Equal("ip_literal", error);
    }

    [Fact]
    public void Rejects_userinfo()
    {
        Assert.False(UrlCanonicalizer.TryCanonicalize("https://user:pass@example.com/", out _, out var error));
        Assert.Equal("userinfo", error);
    }

    [Theory]
    [InlineData("https://example.com:22/")]
    [InlineData("https://example.com:8080/")]
    public void Rejects_unusual_ports(string input)
    {
        Assert.False(UrlCanonicalizer.TryCanonicalize(input, out _, out var error));
        Assert.Equal("port", error);
    }

    [Fact]
    public void Adds_https_to_bare_host()
    {
        Assert.True(UrlCanonicalizer.TryCanonicalize("example.com/a", out var uri, out _));
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("example.com", uri.Host);
    }

    [Fact]
    public void Lowercases_host_and_drops_fragment()
    {
        Assert.True(UrlCanonicalizer.TryCanonicalize("HTTPS://Example.COM/A#section", out var uri, out _));
        Assert.Equal("https://example.com/A", uri.AbsoluteUri);
    }

    [Fact]
    public void Normalizes_root_path()
    {
        Assert.True(UrlCanonicalizer.TryCanonicalize("https://example.com", out var uri, out _));
        Assert.Equal("https://example.com/", uri.AbsoluteUri);
    }

    [Fact]
    public void Rejects_absurd_length()
    {
        var input = "https://example.com/" + new string('a', UrlCanonicalizer.MaxLength);
        Assert.False(UrlCanonicalizer.TryCanonicalize(input, out _, out var error));
        Assert.Equal("too_long", error);
    }
}
