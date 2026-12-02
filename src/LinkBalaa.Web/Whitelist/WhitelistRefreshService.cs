using System.Net;
using LinkBalaa.Web.Configuration;
using LinkBalaa.Web.Data;
using LinkBalaa.Web.Domain;
using Microsoft.Extensions.Options;

namespace LinkBalaa.Web.Whitelist;

/// <summary>
/// Owns the whitelist file under wwwroot. It is read at startup, served publicly as
/// /whitelist.txt, and rewritten in place after a successful pull. The pull is optional:
/// with no WhitelistUrl the app runs entirely from the local file.
/// </summary>
public sealed class WhitelistRefreshService : BackgroundService
{
    private readonly LinkBalaaOptions _options;
    private readonly WhitelistStore _store;
    private readonly AppDb _db;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<WhitelistRefreshService> _logger;
    private readonly HttpClient _http;
    private string? _etag;

    public WhitelistRefreshService(
        IOptions<LinkBalaaOptions> options,
        WhitelistStore store,
        AppDb db,
        IWebHostEnvironment environment,
        ILogger<WhitelistRefreshService> logger)
    {
        _options = options.Value;
        _store = store;
        _db = db;
        _environment = environment;
        _logger = logger;

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LinkBalaa/1.0");
    }

    private string WhitelistPath => Path.Combine(WebRoot, _options.WhitelistFile);

    private string WebRoot => string.IsNullOrEmpty(_environment.WebRootPath)
        ? Path.Combine(_environment.ContentRootPath, "wwwroot")
        : _environment.WebRootPath;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await LoadLocalAsync(stoppingToken);

        if (string.IsNullOrWhiteSpace(_options.WhitelistUrl))
        {
            _logger.LogInformation("No whitelist URL configured; running from {Path}", WhitelistPath);
            return;
        }

        await RefreshAsync(stoppingToken);

        var interval = TimeSpan.FromHours(Math.Max(1, _options.RefreshHours));
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RefreshAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
    }

    private async Task LoadLocalAsync(CancellationToken cancellationToken)
    {
        try
        {
            var path = WhitelistPath;

            if (!File.Exists(path))
            {
                _logger.LogWarning("No whitelist file at {Path}", path);
                return;
            }

            var text = await File.ReadAllTextAsync(path, cancellationToken);

            if (Apply(text, $"file:{_options.WhitelistFile}"))
            {
                _logger.LogInformation("Loaded whitelist from {Path}", path);
            }
            else
            {
                _logger.LogWarning("Whitelist file at {Path} had no usable entries", path);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not load the whitelist file");
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(_options.WhitelistUrl, UriKind.Absolute, out var uri))
        {
            _store.RecordFailure("invalid whitelist url");
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (!string.IsNullOrEmpty(_etag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", _etag);
            }

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                _store.RecordAttempt();
                _logger.LogInformation("Whitelist unchanged");
                return;
            }

            response.EnsureSuccessStatusCode();

            var text = await ReadCappedAsync(response, _options.MaxWhitelistBytes, cancellationToken);

            if (!Apply(text, uri.ToString()))
            {
                _store.RecordFailure("remote whitelist was empty; kept previous");
                _logger.LogWarning("Remote whitelist was empty; keeping the previous list");
                return;
            }

            _etag = response.Headers.ETag?.ToString();
            await TryWriteAsync(text, cancellationToken);

            await _db.SaveWhitelistVersionAsync(
                _etag,
                DateTimeOffset.UtcNow,
                _store.Status.EntryCount,
                "ok",
                cancellationToken);

            await _db.PurgeExpiredAsync(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _store.RecordFailure(ex.Message);
            _logger.LogWarning(ex, "Whitelist refresh failed; keeping the previous list");
        }
    }

    private bool Apply(string text, string source)
    {
        var warnings = new List<string>();
        var matcher = WhitelistMatcher.Parse(text.Split('\n'), warnings);

        if (matcher.Count == 0)
        {
            return false;
        }

        _store.Replace(matcher, source);

        foreach (var warning in warnings)
        {
            _logger.LogWarning("whitelist: {Warning}", warning);
        }

        return true;
    }

    private async Task TryWriteAsync(string content, CancellationToken cancellationToken)
    {
        var path = WhitelistPath;
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        try
        {
            Directory.CreateDirectory(WebRoot);
            await File.WriteAllTextAsync(temporary, content, cancellationToken);
            File.Move(temporary, path, overwrite: true);
            _logger.LogInformation("Whitelist written to {Path}", path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not write the whitelist to {Path}; keeping the in-memory list", path);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }

    private static async Task<string> ReadCappedAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException($"whitelist exceeded {maxBytes} bytes");
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }
}
