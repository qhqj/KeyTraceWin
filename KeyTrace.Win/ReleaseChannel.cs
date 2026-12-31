using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace KeyTrace.Win;

internal record WindowsRelease(Version Version, int Size, string Digest)
{
    public string FileName => $"KeyTrace-{Version}-win-x64.zip";
    public string Url => $"https://github.com/qhqj/KeyTraceWin/releases/download/v{Version}/{FileName}";
}

// The only network entry points. Neither the channel, host nor install location are user-supplied.
internal static class ReleaseChannel
{
    private const int MaxBytes = 160 * 1024 * 1024;
    private const string Root = "https://github.com/qhqj/KeyTraceWin/releases";
    internal static readonly Version Current = Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    internal static readonly string[] Contents = ["KeyTrace.exe", "Start here.txt", "PRIVACY.md", "NOTICE.md",
        "LICENSE", "Apache-2.0.txt", "DotNet-LICENSE.txt", "Desktop-LICENSE.txt", "DotNet-NOTICES.txt"];
    internal static Version StableVersion(Uri? redirect)
    {
        const string path = Root + "/download/v", suffix = "/SHA256SUMS";
        if (redirect is not { IsAbsoluteUri: true } || !redirect.AbsoluteUri.StartsWith(path, StringComparison.Ordinal) ||
            !redirect.AbsoluteUri.EndsWith(suffix, StringComparison.Ordinal) ||
            !Version.TryParse(redirect.AbsoluteUri[path.Length..^suffix.Length], out var version) || version.Build < 0 ||
            version.Revision >= 0 || redirect.AbsoluteUri != path + version + suffix)
            throw new InvalidDataException("Release tag");
        return version;
    }

    internal static WindowsRelease ReadChecksum(Version version, long? size, string line)
    {
        if (size is null or <= 0 or > MaxBytes) throw new InvalidDataException("Asset size");
        var release = new WindowsRelease(version, (int)size, "");
        line = line.TrimEnd('\r', '\n');
        if (line.Length < 66 || line[64..] != "  " + release.FileName || !line[..64].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("SHA256SUMS");
        return release with { Digest = line[..64] };
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KeyTraceWin-Updater");
        return client;
    }
    internal static async Task<WindowsRelease?> CheckAsync(CancellationToken token, Version? current = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var client = CreateClient();
        // Stable Releases redirects to an exact tag even when anonymous REST API quotas run out.
        using var result = await client.GetAsync(Root + "/latest/download/SHA256SUMS",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if ((int)result.StatusCode is not (301 or 302 or 303 or 307 or 308))
            throw new HttpRequestException($"HTTP {(int)result.StatusCode}");
        var version = StableVersion(result.Headers.Location);
        if (version <= (current ?? Current)) return null;
        using var checksum = await OpenAsset(client, HttpMethod.Get, result.Headers.Location!, timeout.Token).ConfigureAwait(false);
        await checksum.Content.LoadIntoBufferAsync(4096, timeout.Token).ConfigureAwait(false);
        var text = await checksum.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        string url = new WindowsRelease(version, 0, "").Url;
        using var asset = await OpenAsset(client, HttpMethod.Head, new Uri(url), timeout.Token).ConfigureAwait(false);
        return ReadChecksum(version, asset.Content.Headers.ContentLength, text);
    }

    internal static bool SafeRedirect(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
        UserInfo: "", IdnHost: "release-assets.githubusercontent.com" or "objects.githubusercontent.com" };

    private static async Task<HttpResponseMessage> OpenAsset(HttpClient client, HttpMethod method, Uri uri, CancellationToken token)
    {
        for (int hop = 0; hop <= 3; hop++)
        {
            using var request = new HttpRequestMessage(method, uri);
            var result = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (result.StatusCode == HttpStatusCode.OK) return result;
            var location = result.Headers.Location;
            result.Dispose();
            if ((int)result.StatusCode is not (301 or 302 or 303 or 307 or 308))
                throw new HttpRequestException($"HTTP {(int)result.StatusCode}");
            if (!SafeRedirect(location)) throw new InvalidDataException("Release host");
            uri = location!;
        }
        throw new InvalidDataException("Too many redirects");
    }

    internal static async Task DownloadAsync(WindowsRelease release, string stage, IProgress<int>? progress,
        CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));
        using var client = CreateClient();
        using var result = await OpenAsset(client, HttpMethod.Get, new Uri(release.Url), timeout.Token).ConfigureAwait(false);
        if (result.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("Content length");
        using var source = await result.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await VerifyAndExtractAsync(release, source, stage, progress, timeout.Token).ConfigureAwait(false);
    }

    internal static async Task VerifyAndExtractAsync(WindowsRelease release, Stream source, string stage,
        IProgress<int>? progress, CancellationToken token)
    {
        using var zip = new FileStream(Path.Combine(stage, "package.zip"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        int total = 0, last = -1;
        while (true)
        {
            int n = await source.ReadAsync(buffer, token).ConfigureAwait(false);
            if (n == 0) break;
            if (n > release.Size - total) throw new InvalidDataException("Extra bytes");
            hash.AppendData(buffer, 0, n);
            await zip.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
            total += n;
            var percent = (int)(total * 100L / release.Size);
            if (percent != last) progress?.Report(last = percent);
        }
        if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256");
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        if (archive.Entries.Count != Contents.Length ||
            !archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal).SetEquals(Contents))
            throw new InvalidDataException("ZIP contents");
        // Only known regular filenames are created. Archive paths and permissions are never applied.
        foreach (var name in Contents)
        {
            var entry = archive.GetEntry(name)!;
            long limit = name == "KeyTrace.exe" ? 240L * 1024 * 1024 : 4L * 1024 * 1024;
            if (entry.Length <= 0 || entry.Length > limit) throw new InvalidDataException(name);
            using var input = entry.Open();
            using var destination = new FileStream(Path.Combine(stage, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            long remaining = entry.Length;
            while (remaining > 0)
            {
                int read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), token).ConfigureAwait(false);
                if (read == 0) throw new InvalidDataException(name);
                await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                remaining -= read;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException(name);
            destination.Flush(true);
        }
    }
}
