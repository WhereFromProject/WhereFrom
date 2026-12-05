using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using WhereFrom.Core;

namespace WhereFrom.Storage;

public sealed record SavedSource(string? DownloadUrl, string? ReferrerUrl, DateTimeOffset SavedAt);
public sealed record SavedSourceEntry(long Size, string Hash, string FileName, SavedSource Source);
public sealed record SavedSourcePage(IReadOnlyList<SavedSourceEntry> Entries, bool HasMore);

/// <summary>Local, explicitly saved source evidence keyed by file contents, not by filename or path.</summary>
public sealed class SavedSourceStore(string databasePath)
{
    private readonly string path = Path.GetFullPath(databasePath);

    public const string FileName = "saved-sources.db";

    public async Task<(bool Added, IReadOnlyList<SavedSource> Records)> SaveAsync(Stream file, string? downloadUrl, string? referrerUrl,
        CancellationToken cancellationToken = default, string? fileName = null)
    {
        var download = ProvenanceUrlSanitizer.Sanitize(downloadUrl) ?? "";
        var referrer = ProvenanceUrlSanitizer.Sanitize(referrerUrl) ?? "";
        if (download.Length == 0 && referrer.Length == 0)
            throw new ArgumentException("At least one HTTP(S) source link is required.");

        var size = file.Length;
        var hash = await ComputeHashAsync(file, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var connection = Open(SqliteOpenMode.ReadWriteCreate);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS saved_sources (
                size INTEGER NOT NULL,
                sha256 TEXT NOT NULL,
                download_url TEXT NOT NULL,
                referrer_url TEXT NOT NULL,
                saved_utc TEXT NOT NULL,
                file_name TEXT NOT NULL DEFAULT '',
                PRIMARY KEY (size, sha256, download_url, referrer_url)
            ) WITHOUT ROWID;
            """;
        command.ExecuteNonQuery();
        if (!HasFileNameColumn(connection, transaction))
        {
            command.CommandText = "ALTER TABLE saved_sources ADD COLUMN file_name TEXT NOT NULL DEFAULT '';";
            command.ExecuteNonQuery();
        }

        command.CommandText = """
            INSERT INTO saved_sources (size, sha256, download_url, referrer_url, saved_utc, file_name)
            VALUES ($size, $hash, $download, $referrer, $saved, $name)
            ON CONFLICT(size, sha256, download_url, referrer_url) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$size", size);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$download", download);
        command.Parameters.AddWithValue("$referrer", referrer);
        command.Parameters.AddWithValue("$saved", DateTimeOffset.UtcNow.ToString("O"));
        var name = Path.GetFileName(fileName) ?? "";
        command.Parameters.AddWithValue("$name", name);
        var changed = command.ExecuteNonQuery() == 1;
        if (!changed && name.Length > 0)
        {
            // Fill the missing display name for records created with the earlier preview.
            command.CommandText = """
                UPDATE saved_sources SET file_name = $name
                WHERE size = $size AND sha256 = $hash AND download_url = $download
                  AND referrer_url = $referrer AND file_name = '';
                """;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return (changed, ReadMatches(connection, size, hash));
    }

    public bool HasRecords => File.Exists(path);

    public async Task<IReadOnlyList<SavedSource>> FindAsync(Stream file, CancellationToken cancellationToken = default)
    {
        if (!HasRecords)
            return [];
        var size = file.Length;
        using (var connection = Open(SqliteOpenMode.ReadOnly))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT 1 FROM saved_sources WHERE size = $size LIMIT 1;";
            command.Parameters.AddWithValue("$size", size);
            if (command.ExecuteScalar() is null)
                return [];
        }

        var hash = await ComputeHashAsync(file, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        using var read = Open(SqliteOpenMode.ReadOnly);
        return ReadMatches(read, size, hash);
    }

    public const int SearchLimit = 100;

    public SavedSourcePage Search(string term)
    {
        if (!HasRecords)
            return new([], false);
        term = term.Trim();
        using var connection = Open(SqliteOpenMode.ReadOnly);
        var name = HasFileNameColumn(connection) ? "file_name" : "''";
        connection.CreateFunction<string, string, string, bool>("matches_source", (fileName, download, referrer) =>
            term.Length == 0 || fileName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || ContainsDomain(download, term) || ContainsDomain(referrer, term));
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT download_url, referrer_url, saved_utc, size, sha256, {name}
            FROM saved_sources WHERE matches_source({name}, download_url, referrer_url)
            ORDER BY saved_utc DESC, size, sha256, download_url, referrer_url
            LIMIT {SearchLimit + 1};
            """;
        using var reader = command.ExecuteReader();
        var entries = new List<SavedSourceEntry>();
        while (reader.Read())
        {
            if (ReadSource(reader) is { } source)
                entries.Add(new(reader.GetInt64(3), reader.GetString(4), reader.GetString(5), source));
        }
        var hasMore = entries.Count > SearchLimit;
        return new(entries.Take(SearchLimit).ToArray(), hasMore);
    }

    public bool Delete(SavedSourceEntry entry)
    {
        if (!HasRecords)
            return false;
        using var connection = Open(SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM saved_sources WHERE size = $size AND sha256 = $hash
              AND download_url = $download AND referrer_url = $referrer AND saved_utc = $saved;
            """;
        command.Parameters.AddWithValue("$size", entry.Size);
        command.Parameters.AddWithValue("$hash", entry.Hash);
        command.Parameters.AddWithValue("$download", entry.Source.DownloadUrl ?? "");
        command.Parameters.AddWithValue("$referrer", entry.Source.ReferrerUrl ?? "");
        command.Parameters.AddWithValue("$saved", entry.Source.SavedAt.ToString("O"));
        return command.ExecuteNonQuery() == 1;
    }

    private static bool ContainsDomain(string url, string term) =>
        ProvenanceUrlSanitizer.GetHttpDomain(url)?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

    private static bool HasFileNameColumn(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM pragma_table_info('saved_sources') WHERE name = 'file_name';";
        return command.ExecuteScalar() is not null;
    }

    private static SavedSource? ReadSource(SqliteDataReader reader)
    {
        var download = ProvenanceUrlSanitizer.Sanitize(reader.GetString(0));
        var referrer = ProvenanceUrlSanitizer.Sanitize(reader.GetString(1));
        return (download is not null || referrer is not null)
            && DateTimeOffset.TryParseExact(reader.GetString(2), "O", null,
                System.Globalization.DateTimeStyles.None, out var time)
            ? new(download, referrer, time) : null;
    }

    private static IReadOnlyList<SavedSource> ReadMatches(SqliteConnection read, long size, string hash)
    {
        using var sources = read.CreateCommand();
        sources.CommandText = """
            SELECT download_url, referrer_url, saved_utc FROM saved_sources
            WHERE size = $size AND sha256 = $hash
            ORDER BY saved_utc DESC, download_url, referrer_url;
            """;
        sources.Parameters.AddWithValue("$size", size);
        sources.Parameters.AddWithValue("$hash", hash);
        using var reader = sources.ExecuteReader();
        var records = new List<SavedSource>();
        while (reader.Read())
            if (ReadSource(reader) is { } source)
                records.Add(source);
        return records;
    }

    private static async Task<string> ComputeHashAsync(Stream file, CancellationToken cancellationToken)
    {
        file.Position = 0;
        return Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 3
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
