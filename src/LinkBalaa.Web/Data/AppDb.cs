using LinkBalaa.Web.Configuration;
using LinkBalaa.Web.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace LinkBalaa.Web.Data;

public sealed class AppDb : ICheckStore
{
    private readonly string _connectionString;
    private readonly ILogger<AppDb> _logger;

    public AppDb(IOptions<LinkBalaaOptions> options, IHostEnvironment environment, ILogger<AppDb> logger)
    {
        _logger = logger;

        var path = options.Value.DatabasePath;
        if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(environment.ContentRootPath, path);
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA busy_timeout=5000;

            CREATE TABLE IF NOT EXISTS url_checks (
                url_hash        TEXT PRIMARY KEY,
                input_host      TEXT NOT NULL,
                final_url       TEXT NULL,
                final_host      TEXT NULL,
                verdict         TEXT NOT NULL,
                reason          TEXT NULL,
                checked_at      INTEGER NOT NULL,
                expires_at      INTEGER NOT NULL,
                whitelist_stamp INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_url_checks_expires ON url_checks(expires_at);

            CREATE TABLE IF NOT EXISTS whitelist_versions (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                fetched_at  INTEGER NOT NULL,
                etag        TEXT NULL,
                entry_count INTEGER NOT NULL,
                status      TEXT NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        _logger.LogInformation("SQLite ready");
    }

    public async Task<CheckResult?> GetFreshAsync(
        string urlHash,
        long whitelistStamp,
        long nowUnix,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT input_host, final_url, final_host, verdict, reason, checked_at
            FROM url_checks
            WHERE url_hash = $hash
              AND whitelist_stamp = $stamp
              AND expires_at > $now
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$hash", urlHash);
        command.Parameters.AddWithValue("$stamp", whitelistStamp);
        command.Parameters.AddWithValue("$now", nowUnix);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var verdict = Enum.TryParse<Verdict>(reader.GetString(3), ignoreCase: true, out var parsed)
            ? parsed
            : Verdict.Unknown;

        return new CheckResult(
            Input: string.Empty,
            Verdict: verdict,
            FinalUrl: reader.IsDBNull(1) ? null : reader.GetString(1),
            FinalHost: reader.IsDBNull(2) ? null : reader.GetString(2),
            Reason: reader.IsDBNull(4) ? null : reader.GetString(4),
            CheckedAt: DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5)),
            Cached: true);
    }

    public async Task UpsertAsync(
        string urlHash,
        string inputHost,
        CheckResult result,
        long whitelistStamp,
        long expiresAtUnix,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO url_checks
                (url_hash, input_host, final_url, final_host, verdict, reason, checked_at, expires_at, whitelist_stamp)
            VALUES
                ($hash, $inputHost, $finalUrl, $finalHost, $verdict, $reason, $checkedAt, $expiresAt, $stamp)
            ON CONFLICT(url_hash) DO UPDATE SET
                input_host      = excluded.input_host,
                final_url       = excluded.final_url,
                final_host      = excluded.final_host,
                verdict         = excluded.verdict,
                reason          = excluded.reason,
                checked_at      = excluded.checked_at,
                expires_at      = excluded.expires_at,
                whitelist_stamp = excluded.whitelist_stamp;
            """;

        command.Parameters.AddWithValue("$hash", urlHash);
        command.Parameters.AddWithValue("$inputHost", inputHost);
        command.Parameters.AddWithValue("$finalUrl", (object?)result.FinalUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$finalHost", (object?)result.FinalHost ?? DBNull.Value);
        command.Parameters.AddWithValue("$verdict", CheckResult.VerdictText(result.Verdict));
        command.Parameters.AddWithValue("$reason", (object?)result.Reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$checkedAt", result.CheckedAt.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$expiresAt", expiresAtUnix);
        command.Parameters.AddWithValue("$stamp", whitelistStamp);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task PurgeExpiredAsync(long nowUnix, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM url_checks WHERE expires_at < $now;";
        command.Parameters.AddWithValue("$now", nowUnix);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveWhitelistVersionAsync(
        string? etag,
        DateTimeOffset fetchedAt,
        int entryCount,
        string status,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO whitelist_versions (fetched_at, etag, entry_count, status)
            VALUES ($fetchedAt, $etag, $entryCount, $status);

            DELETE FROM whitelist_versions
            WHERE id NOT IN (SELECT id FROM whitelist_versions ORDER BY id DESC LIMIT 100);
            """;
        command.Parameters.AddWithValue("$fetchedAt", fetchedAt.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$etag", (object?)etag ?? DBNull.Value);
        command.Parameters.AddWithValue("$entryCount", entryCount);
        command.Parameters.AddWithValue("$status", status);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
