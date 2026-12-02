using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using LinkBalaa.Web.Configuration;
using Microsoft.Extensions.Options;

namespace LinkBalaa.Web.Domain;

/// <summary>
/// The SSRF boundary. Every outbound request goes through here, and every redirect hop
/// is resolved, validated and pinned before a socket is opened.
/// </summary>
public sealed class SafeHttpFetcher : IUrlFetcher, IDisposable
{
    private const int MaxMetaBytes = 64 * 1024;

    private static readonly Regex MetaTagRegex =
        new(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RefreshRegex =
        new(@"(?:http-equiv|name)\s*=\s*['""]?\s*refresh\s*['""]?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UrlAttrRegex =
        new(@"url\s*=\s*['""]?([^'"">\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HttpClient _client;
    private readonly LinkBalaaOptions _options;

    public SafeHttpFetcher(IOptions<LinkBalaaOptions> options, ILogger<SafeHttpFetcher> logger)
    {
        _options = options.Value;

        var handler = new SocketsHttpHandler
        {
            // Redirects are walked by hand so every hop can be validated.
            AllowAutoRedirect = false,
            UseCookies = false,

            // A proxy would mean we validate the proxy's address, not the target's.
            UseProxy = false,

            AutomaticDecompression = DecompressionMethods.None,
            ConnectCallback = ConnectAsync,
            PooledConnectionLifetime = TimeSpan.FromSeconds(30),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        };

        _client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        _client.DefaultRequestHeaders.UserAgent.ParseAdd("LinkBalaa/1.0");
        _client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8");
    }

    public async Task<FetchOutcome> FollowAsync(Uri start, CancellationToken cancellationToken)
    {
        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(TimeSpan.FromSeconds(_options.TotalTimeoutSeconds));

        var current = start;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var hop = 0; hop <= _options.MaxHops; hop++)
        {
            if (!IsHttp(current))
            {
                return new FetchOutcome(FetchStatus.Failed, null, Reasons.UnsupportedScheme);
            }

            if (!seen.Add(current.AbsoluteUri))
            {
                return new FetchOutcome(FetchStatus.Failed, null, Reasons.RedirectLoop);
            }

            using var hopCts = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
            hopCts.CancelAfter(TimeSpan.FromSeconds(_options.PerHopTimeoutSeconds));

            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, hopCts.Token);
            }
            catch (OperationCanceledException)
            {
                return new FetchOutcome(FetchStatus.Failed, null, Reasons.Timeout);
            }
            catch (Exception ex)
            {
                if (FindInner<BlockedAddressException>(ex) is not null)
                {
                    return new FetchOutcome(FetchStatus.Failed, null, Reasons.BlockedIp);
                }

                return new FetchOutcome(
                    FetchStatus.Failed,
                    null,
                    ex is HttpRequestException http ? MapError(http) : Reasons.FetchFailed);
            }

            using (response)
            {
                if (IsRedirect(response.StatusCode))
                {
                    var location = response.Headers.Location;
                    if (location is null)
                    {
                        return new FetchOutcome(FetchStatus.Completed, current, null);
                    }

                    try
                    {
                        current = location.IsAbsoluteUri ? location : new Uri(current, location);
                    }
                    catch (UriFormatException)
                    {
                        return new FetchOutcome(FetchStatus.Failed, null, Reasons.UnsupportedScheme);
                    }

                    continue;
                }

                // Some shorteners answer 200 with a meta refresh instead of a 3xx.
                if (response.StatusCode == HttpStatusCode.OK && IsHtml(response) && hop < _options.MaxHops)
                {
                    string? target;
                    try
                    {
                        target = await ReadMetaRefreshAsync(response, hopCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return new FetchOutcome(FetchStatus.Failed, null, Reasons.Timeout);
                    }
                    catch
                    {
                        target = null;
                    }

                    if (target is not null)
                    {
                        try
                        {
                            current = new Uri(current, target);
                            continue;
                        }
                        catch (UriFormatException)
                        {
                            // Fall through and treat the current URL as final.
                        }
                    }
                }

                return new FetchOutcome(FetchStatus.Completed, current, null);
            }
        }

        return new FetchOutcome(FetchStatus.Failed, null, Reasons.TooManyRedirects);
    }

    private static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var port = context.DnsEndPoint.Port;

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
        {
            addresses = new[] { literal };
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        }

        if (addresses.Length == 0)
        {
            throw new HttpRequestException("dns_empty");
        }

        // Reject the whole host if any resolved address is private. Partial trust is
        // not worth the risk of a rebinding race.
        foreach (var address in addresses)
        {
            if (SsrfGuard.IsBlocked(address))
            {
                throw new BlockedAddressException(address);
            }
        }

        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };

            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                socket.Dispose();
                last = ex;
            }
        }

        throw new HttpRequestException("connection_failed", last);
    }

    private static async Task<string?> ReadMetaRefreshAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

        var buffer = new byte[MaxMetaBytes];
        var total = 0;

        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total == 0)
        {
            return null;
        }

        var html = Encoding.UTF8.GetString(buffer, 0, total);

        foreach (Match tag in MetaTagRegex.Matches(html))
        {
            if (!RefreshRegex.IsMatch(tag.Value))
            {
                continue;
            }

            var url = UrlAttrRegex.Match(tag.Value);
            if (!url.Success)
            {
                continue;
            }

            var target = WebUtility.HtmlDecode(url.Groups[1].Value).Trim();
            if (target.Length > 0 && !target.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            {
                return target;
            }
        }

        return null;
    }

    private static bool IsHttp(Uri uri) =>
        uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
        uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsRedirect(HttpStatusCode status) =>
        (int)status is >= 300 and < 400 && status != HttpStatusCode.NotModified;

    private static bool IsHtml(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true;

    private static string MapError(HttpRequestException exception) => exception.HttpRequestError switch
    {
        HttpRequestError.NameResolutionError => Reasons.DnsError,
        HttpRequestError.SecureConnectionError => Reasons.TlsError,
        HttpRequestError.ConnectionError => Reasons.ConnectionRefused,
        _ => Reasons.FetchFailed,
    };

    private static T? FindInner<T>(Exception exception) where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }

    public void Dispose() => _client.Dispose();

    private sealed class BlockedAddressException(IPAddress address)
        : Exception($"Blocked address {address}");
}
