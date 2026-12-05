using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WhereFrom.Core;
using Xunit;

namespace WhereFrom.Core.Tests;

public sealed class ReleaseUpdatesTests
{
    private const string Tag = "v0.7.0";
    private const string SetupName = "WhereFrom-0.7.0-win-x64-Setup.exe";
    private static readonly Version Installed = new(0, 6, 0, 0);
    private static readonly Version Offered = new(0, 7, 0);
    private static readonly byte[] Setup = "test only; no executable bytes"u8.ToArray();
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static readonly byte[] Manifest = Encoding.UTF8.GetBytes(Digest(Setup) + "  " + SetupName + "\n");
    private static readonly Uri GitHubRedirect = new("https://release-assets.githubusercontent.com/fake/asset?download=1");
    private static string AssetUrl(string name) => $"{ReleaseUpdates.ReleasesPage}/download/{Tag}/{name}";

    [Fact]
    public async Task DoesNotOfferSameOrOlderRelease()
    {
        using var http = Client(_ => JsonRelease());
        var service = new ReleaseUpdates(http);
        Assert.Null(await service.CheckAsync(new Version(0, 7, 0, 0)));
        Assert.Null(await service.CheckAsync(new Version(0, 8, 0, 0)));
    }

    [Fact]
    public async Task StableNewerReleaseOffersMatchingAssetWithoutDownloadingIt()
    {
        using var http = Client(uri =>
        {
            Assert.Equal("api.github.com", uri.Host);
            return JsonRelease();
        });
        Assert.Equal(new WindowsUpdate(Offered, true), await new ReleaseUpdates(http).CheckAsync(Installed));
    }

    [Fact]
    public async Task MissingInstallerDoesNotEnableSetup()
    {
        using var http = Client(_ => JsonRelease(includeInstaller: false));
        Assert.Equal(new WindowsUpdate(Offered, false), await new ReleaseUpdates(http).CheckAsync(Installed));
    }

    [Fact]
    public async Task PrereleaseIsNotAcceptedAsStable()
    {
        using var http = Client(_ => JsonRelease(prerelease: true));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdates(http).CheckAsync(Installed));
    }

    [Fact]
    public async Task RejectsForeignAssetEvenWhenNameMatches()
    {
        using var http = Client(_ => JsonRelease(setupUrl: "https://example.test/" + SetupName));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdates(http).CheckAsync(Installed));
    }

    [Fact]
    public async Task ValidatedRedirectAndMatchingChecksumPrepareTheInstaller()
    {
        using var http = Client(uri => uri.Host == "api.github.com" ? JsonRelease()
            : uri.AbsoluteUri == AssetUrl("SHA256SUMS.txt") ? Body(Manifest)
            : uri.AbsoluteUri == AssetUrl(SetupName) ? Redirect(GitHubRedirect)
            : uri == GitHubRedirect ? Body(Setup) : throw new InvalidOperationException(uri.ToString()));
        using var output = new MemoryStream();
        await new ReleaseUpdates(http).PrepareInstallerAsync(Installed, Offered, output);
        Assert.Equal(Setup, output.ToArray());
    }

    [Theory]
    [InlineData("https://github.com.example.test/releases/evil")]
    [InlineData("http://release-assets.githubusercontent.com/fake")]
    [InlineData("https://release-assets.githubusercontent.com:444/fake")]
    public async Task RefusesUntrustedAssetRedirect(string redirect)
    {
        using var http = Client(uri => uri.Host == "api.github.com" ? JsonRelease()
            : uri.AbsoluteUri == AssetUrl("SHA256SUMS.txt") ? Redirect(new Uri(redirect))
            : throw new InvalidOperationException("An untrusted redirect was followed."));
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdates(http).PrepareInstallerAsync(Installed, Offered, output));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task RefusesTamperedInstallerEvenWhenLengthMatches()
    {
        var altered = (byte[])Setup.Clone();
        altered[0] ^= 1;
        using var http = Client(uri => uri.Host == "api.github.com" ? JsonRelease()
            : uri.AbsoluteUri == AssetUrl("SHA256SUMS.txt") ? Body(Manifest) : Body(altered));
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdates(http).PrepareInstallerAsync(Installed, Offered, output));
    }

    [Fact]
    public async Task DoesNotDownloadAReleaseOtherThanTheOneOffered()
    {
        using var http = Client(uri => uri.Host == "api.github.com" ? JsonRelease()
            : throw new InvalidOperationException("A newer or different update was unexpectedly downloaded."));
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ReleaseUpdates(http).PrepareInstallerAsync(Installed, new Version(0, 6, 1), output));
    }

    private static HttpResponseMessage JsonRelease(bool includeInstaller = true, string? setupUrl = null, bool prerelease = false)
    {
        var assets = new List<object>
        {
            new { name = "SHA256SUMS.txt", size = Manifest.Length, state = "uploaded",
                digest = "sha256:" + Digest(Manifest), browser_download_url = AssetUrl("SHA256SUMS.txt") }
        };
        if (includeInstaller)
            assets.Add(new { name = SetupName, size = Setup.Length, state = "uploaded",
                digest = "sha256:" + Digest(Setup), browser_download_url = setupUrl ?? AssetUrl(SetupName) });
        return Body(JsonSerializer.SerializeToUtf8Bytes(new { tag_name = Tag, prerelease, draft = false, assets }));
    }

    private static HttpResponseMessage Body(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private static HttpResponseMessage Redirect(Uri location) => new(HttpStatusCode.Found)
    {
        Headers = { Location = location }
    };

    private static HttpClient Client(Func<Uri, HttpResponseMessage> response) => new(new FakeHandler(response));

    private sealed class FakeHandler(Func<Uri, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response(request.RequestUri!));
    }
}
