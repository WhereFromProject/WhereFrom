using WhereFrom.Core;
using WhereFrom.Storage;
using Xunit;

namespace WhereFrom.Storage.Tests;

public sealed class DownloadStoreTests
{
    [Fact]
    public void HistoryPagesUseCompletionTimeAndStableTieOrder()
    {
        var directory = Directory.CreateTempSubdirectory("wherefrom-history-");
        try
        {
            var file = Path.Combine(directory.FullName, "sample%_中.txt");
            File.WriteAllText(file, "test");
            var store = new DownloadStore(Path.Combine(directory.FullName, "records.db"));
            Assert.False(store.HasHistory());
            Assert.Empty(store.ReadHistory(new("")).Entries);
            Assert.False(File.Exists(store.DatabasePath));
            var completed = DateTimeOffset.UtcNow;
            for (var id = 0; id < 56; id++)
            {
                Assert.True(store.Save(new BrowserDownload("edge", id.ToString(), file, completed, completed,
                    $"https://fixture.example/{id}", null, null, false)));
            }
            Assert.True(store.Save(new BrowserDownload("chrome", "older", file, completed.AddDays(-1),
                completed.AddDays(-1), "https://fixture.example/older", "https://cdn.example/file", null, false)));

            var first = store.ReadHistory(new(" %_中 "));
            var next = store.ReadHistory(new(" %_中 "), first.Next);
            Assert.NotNull(first.Next);
            Assert.Null(next.Next);
            Assert.Equal(50, first.Entries.Count);
            Assert.Equal(7, next.Entries.Count);
            Assert.Equal(Enumerable.Range(0, 56).Reverse().Select(id => $"https://fixture.example/{id}")
                .Append("https://fixture.example/older"),
                first.Entries.Concat(next.Entries).Select(entry => entry.Download.InitialUrl));
            Assert.Empty(store.ReadHistory(new("older")).Entries); // URL paths are outside the search fields.
            Assert.Equal("cdn.example", Assert.Single(store.ReadHistory(new("fixture.example", "chrome")).Entries).SourceDomain);
            Assert.Single(store.ReadHistory(new("cdn.example")).Entries);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveIsPrivatePersistentAndIdempotent()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wherefrom-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, "download.txt");
            File.WriteAllText(file, "test");
            var dbPath = Path.Combine(directory, "records.db");
            var store = new DownloadStore(dbPath);
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);
            var item = new BrowserDownload("chrome", "42", file, start, start.AddSeconds(3),
                "https://example.com/file?token=private#part",
                "https://cdn.example.com/file?signature=private",
                "https://example.com/page?session=private", false);

            Assert.True(store.Save(item));
            Assert.True(new DownloadStore(dbPath).HasHistory());
            Assert.False(store.Save(item));
            var found = Assert.Single(new DownloadStore(dbPath).FindByPath(file));
            Assert.Equal("https://example.com/file", found.InitialUrl);
            Assert.Equal("https://cdn.example.com/file", found.FinalUrl);
            Assert.Equal("https://example.com/page", found.ReferrerUrl);
            Assert.DoesNotContain("private", File.ReadAllText(dbPath, System.Text.Encoding.Latin1));
            Assert.Equal(1, store.Clear());
            Assert.False(store.HasHistory());
            Assert.Empty(store.FindByPath(file));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void IncognitoAndUnusableUrlsAreNotSaved()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wherefrom-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, "sample.txt");
            File.WriteAllText(file, "test");
            var store = new DownloadStore(Path.Combine(directory, "records.db"));
            var now = DateTimeOffset.UtcNow;
            Assert.False(store.Save(new BrowserDownload("edge", "1", file, now, now,
                "https://example.com/?token=private", null, null, true)));
            Assert.False(store.Save(new BrowserDownload("edge", "2", file, now, now,
                "file:///C:/secret", null, null, false)));
            Assert.False(File.Exists(store.DatabasePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CorruptDatabaseIsReported()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wherefrom-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var database = Path.Combine(directory, "records.db");
            File.WriteAllText(database, "not a database");
            Assert.ThrowsAny<Exception>(() => new DownloadStore(database).FindByPath("C:\\sample.txt"));
            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => new DownloadStore(database).ReadHistory(new("")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
