using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WhereFrom.Core;

public sealed record WindowsUpdate(Version Version, bool HasInstaller);

/// <summary>Checks only the stable release channel of the official WhereFrom GitHub repository.</summary>
public sealed class ReleaseUpdates(HttpClient http)
{
    public const string ReleasesPage = "https://github.com/WhereFromProject/WhereFrom/releases";
    private const string LatestApi = "https://api.github.com/repos/WhereFromProject/WhereFrom/releases/latest";
    private const string ChecksumName = "SHA256SUMS.txt";
    private const int MaxMetadata = 256 * 1024;
    private const int MaxChecksum = 64 * 1024;
    private const int MaxInstaller = 250 * 1024 * 1024;

    public static HttpClient CreateHttpClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    public async Task<WindowsUpdate?> CheckAsync(Version installed, CancellationToken token = default)
    {
        var current = await ReadLatestAsync(installed, token).ConfigureAwait(false);
        return current is null ? null : new(current.Version, current.Setup is not null && current.Checksums is not null);
    }

    // The caller supplies a unique, newly created destination. It must discard it if verification fails.
    public async Task<byte[]> PrepareInstallerAsync(Version installed, Version requested, Stream destination,
        CancellationToken token = default)
    {
        var current = await ReadLatestAsync(installed, token).ConfigureAwait(false);
        if (current is null || current.Version != requested || current.Setup is not { } setup ||
            current.Checksums is not { } checksum)
            throw new InvalidDataException("The requested release no longer provides an update installer.");

        var checksumBytes = await ReadSmallAsync(checksum.Url, MaxChecksum, redirects: true, token).ConfigureAwait(false);
        if (checksumBytes.Length != checksum.Size)
            throw new InvalidDataException("Checksum length differs from release metadata.");
        if (checksum.Digest is { } advertisedChecksum
            && !CryptographicOperations.FixedTimeEquals(advertisedChecksum, SHA256.HashData(checksumBytes)))
            throw new InvalidDataException("Checksum asset digest differs from release metadata.");

        var expected = ReadChecksum(checksumBytes, setup.Name);
        if (setup.Digest is { } advertisedSetup
            && !CryptographicOperations.FixedTimeEquals(advertisedSetup, expected))
            throw new InvalidDataException("Installer digest differs between release metadata and the checksum file.");

        using var response = await GetAsync(setup.Url, redirects: true, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is { } count && count != setup.Size)
            throw new InvalidDataException("Installer length differs from release metadata.");

        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        var total = 0L;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > setup.Size)
                throw new InvalidDataException("Installer exceeds its expected length.");
            hash.AppendData(buffer.AsSpan(0, read));
            await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
        }
        if (total != setup.Size || !CryptographicOperations.FixedTimeEquals(expected, hash.GetHashAndReset()))
            throw new InvalidDataException("Installer SHA-256 verification failed.");
        await destination.FlushAsync(token).ConfigureAwait(false);
        return expected;
    }

    private async Task<Latest?> ReadLatestAsync(Version installed, CancellationToken token)
    {
        var metadata = await ReadSmallAsync(new Uri(LatestApi), MaxMetadata, redirects: false, token).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(metadata);
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("An unstable release was returned by the stable update channel.");
        var tag = release.GetProperty("tag_name").GetString();
        if (tag is null || tag.Length < 2 || tag[0] != 'v' ||
            !Version.TryParse(tag[1..], out var latest) || latest.Build < 0 || latest.Revision >= 0
            || tag[1..] != latest.ToString(3))
            throw new InvalidDataException("Invalid release version returned by the stable update channel.");

        var normalizedInstalled = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        if (latest <= normalizedInstalled)
            return null;
        var assets = release.GetProperty("assets");
        return new(latest, FindAsset(assets, tag, $"WhereFrom-{latest}-win-x64-Setup.exe", MaxInstaller),
            FindAsset(assets, tag, ChecksumName, MaxChecksum));
    }

    private static Asset? FindAsset(JsonElement assets, string tag, string name, int limit)
    {
        Asset? result = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name)
                continue;
            var url = new Uri($"{ReleasesPage}/download/{tag}/{name}");
            if (result is not null || asset.GetProperty("browser_download_url").GetString() != url.AbsoluteUri ||
                asset.GetProperty("state").GetString() != "uploaded" ||
                !asset.GetProperty("size").TryGetInt32(out var size) || size <= 0 || size > limit)
                throw new InvalidDataException("Invalid release asset.");
            var digest = asset.TryGetProperty("digest", out var field) && field.ValueKind != JsonValueKind.Null
                ? ParseDigest(field.GetString()) : null;
            result = new(name, url, size, digest);
        }
        return result;
    }

    private static byte[] ParseDigest(string? digest)
    {
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid release asset digest.");
        return ParseSha256(digest.AsSpan(7));
    }

    private static byte[] ParseSha256(ReadOnlySpan<char> text)
    {
        if (text.Length != 64)
            throw new InvalidDataException("Invalid SHA-256 value.");
        try { return Convert.FromHexString(text); }
        catch (FormatException error) { throw new InvalidDataException("Invalid SHA-256 value.", error); }
    }

    private static byte[] ReadChecksum(byte[] content, string setupName)
    {
        using var lines = new StringReader(Encoding.UTF8.GetString(content).TrimStart('\uFEFF'));
        byte[]? checksum = null;
        while (lines.ReadLine() is { } line)
        {
            var split = line.IndexOfAny([' ', '\t']);
            if (split < 0 || line[(split + 1)..].Trim().TrimStart('*') != setupName)
                continue;
            if (checksum is not null)
                throw new InvalidDataException("The checksum file has duplicate installer entries.");
            checksum = ParseSha256(line.AsSpan(0, split));
        }
        return checksum ?? throw new InvalidDataException("The checksum file does not include this installer.");
    }

    private async Task<byte[]> ReadSmallAsync(Uri uri, int limit, bool redirects, CancellationToken token)
    {
        using var response = await GetAsync(uri, redirects, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is { } expected && expected > limit)
            throw new InvalidDataException("The update response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > limit)
                throw new InvalidDataException("The update response is too large.");
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    private async Task<HttpResponseMessage> GetAsync(Uri uri, bool redirects, CancellationToken token)
    {
        for (var hop = 0; hop <= 3; hop++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, uri);
            message.Headers.UserAgent.ParseAdd("WhereFrom-Update");
            var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return response;
            try
            {
                if (!redirects || hop == 3 || response.Headers.Location is not { } location ||
                    response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                        HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                    throw new HttpRequestException("The official update request failed.", null, response.StatusCode);

                var candidate = new Uri(uri, location);
                if (!IsAllowedAssetRedirect(candidate))
                    throw new InvalidDataException("The update download redirected outside GitHub's release asset service.");
                uri = candidate;
            }
            finally { response.Dispose(); }
        }
        throw new InvalidOperationException("Unreachable update redirect state.");
    }

    private static bool IsAllowedAssetRedirect(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && uri.Fragment.Length == 0
        && uri.IdnHost is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    private sealed record Latest(Version Version, Asset? Setup, Asset? Checksums);
    private sealed record Asset(string Name, Uri Url, int Size, byte[]? Digest);
}
