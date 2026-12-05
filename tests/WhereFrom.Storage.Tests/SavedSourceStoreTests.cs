using System.Text;
using Xunit;
using WhereFrom.Storage;

namespace WhereFrom.Storage.Tests;

public sealed class SavedSourceStoreTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("wf-sources-");

    private SavedSourceStore OpenStore() => new(Path.Combine(folder.FullName, SavedSourceStore.FileName));
    private static MemoryStream Sample(string value) => new(Encoding.UTF8.GetBytes(value));

    [Fact]
    public async Task LookupBeforeSaveDoesNotCreateAStore()
    {
        var store = OpenStore();
        using var file = Sample("payload");
        Assert.Empty(await store.FindAsync(file));
        Assert.Empty(folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task ReopensStoreAndMatchesRenamedFileButNotSameNameAndSize()
    {
        var original = Path.Combine(folder.FullName, "installer.bin");
        var renamed = Path.Combine(folder.FullName, "renamed.bin");
        File.WriteAllText(original, "test payload A");
        await using (var file = File.OpenRead(original))
            Assert.True((await OpenStore().SaveAsync(file, "https://cdn.example/file?q=private#fragment",
                "https://publisher.example/releases#file")).Added);
        File.Move(original, renamed);
        File.WriteAllText(original, "test payload B");

        await using var moved = File.OpenRead(renamed);
        var record = Assert.Single(await OpenStore().FindAsync(moved));
        Assert.Equal("https://cdn.example/file", record.DownloadUrl);
        Assert.Equal("https://publisher.example/releases", record.ReferrerUrl);
        await using var replacement = File.OpenRead(original);
        Assert.Equal(moved.Length, replacement.Length);
        Assert.Empty(await OpenStore().FindAsync(replacement));
    }

    [Fact]
    public async Task PreservesDistinctSourcesAndIgnoresDuplicateSanitizedPairs()
    {
        var store = OpenStore();
        using var file = Sample("same bytes");
        Assert.True((await store.SaveAsync(file, "https://first.example/file", null)).Added);
        Assert.True((await store.SaveAsync(file, null, "https://second.example/page")).Added);
        Assert.False((await store.SaveAsync(file, "https://first.example/file?secret", null)).Added);
        var records = await store.FindAsync(file);
        Assert.Equal(2, records.Count);
        Assert.Contains(records, record => record is { DownloadUrl: "https://first.example/file", ReferrerUrl: null });
        Assert.Contains(records, record => record is { DownloadUrl: null, ReferrerUrl: "https://second.example/page" });
    }

    [Fact]
    public async Task RejectsUnsafeLinksWithoutCreatingDatabase()
    {
        var store = OpenStore();
        using var file = Sample("payload");
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(file,
            "https://user:password@example.test/file", "file:///C:/test.txt"));
        Assert.False(store.HasRecords);
    }

    [Fact]
    public async Task CancelledSaveDoesNotCreateDatabase()
    {
        var store = OpenStore();
        using var file = Sample("payload");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(file,
            "https://cdn.example/file", null, new CancellationToken(canceled: true)));
        Assert.False(store.HasRecords);
    }

    [Fact]
    public async Task SearchAndDeleteUseDisplayNameOrDomainWithoutAffectingOtherSources()
    {
        using var file = Sample("same bytes");
        var store = OpenStore();
        await store.SaveAsync(file, "https://cdn.example/download", "https://site.example/page",
            fileName: "安装器.exe");
        await store.SaveAsync(file, "https://mirror.example/latest", null, fileName: "copy.exe");
        Assert.Empty(store.Search("download").Entries); // Domain and file name only.
        var entry = Assert.Single(store.Search("SITE.EXAMPLE").Entries);
        Assert.Equal("安装器.exe", entry.FileName);
        Assert.Single(store.Search("安装").Entries);
        Assert.True(store.Delete(entry));
        Assert.False(store.Delete(entry));
        Assert.Equal("https://mirror.example/latest", Assert.Single(await store.FindAsync(file)).DownloadUrl);
    }

    [Fact]
    public async Task OlderPreviewRecordsRemainSearchableAndCanGainADisplayName()
    {
        var path = Path.Combine(folder.FullName, SavedSourceStore.FileName);
        using var file = Sample("payload");
        using (var seed = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString()))
        {
            seed.Open();
            using var command = seed.CreateCommand();
            command.CommandText = """
                CREATE TABLE saved_sources (size INTEGER NOT NULL, sha256 TEXT NOT NULL, download_url TEXT NOT NULL,
                    referrer_url TEXT NOT NULL, saved_utc TEXT NOT NULL,
                    PRIMARY KEY (size, sha256, download_url, referrer_url)) WITHOUT ROWID;
                INSERT INTO saved_sources VALUES ($size, $hash, 'https://old.example/file', '', $saved);
                """;
            command.Parameters.AddWithValue("$size", file.Length);
            command.Parameters.AddWithValue("$hash", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.ToArray())));
            command.Parameters.AddWithValue("$saved", DateTimeOffset.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
        }
        var store = OpenStore();
        Assert.Equal("", Assert.Single(store.Search("old.example").Entries).FileName);
        Assert.Single(await store.FindAsync(file));
        Assert.False((await store.SaveAsync(file, "https://old.example/file", null, fileName: "renamed.exe")).Added);
        var entry = Assert.Single(store.Search("renamed").Entries);
        Assert.Equal("renamed.exe", entry.FileName);
        Assert.True(store.Delete(entry));
        Assert.Empty(await store.FindAsync(file));
    }


    public void Dispose() => folder.Delete(recursive: true);
}
