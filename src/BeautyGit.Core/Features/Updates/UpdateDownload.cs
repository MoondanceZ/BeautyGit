using System.Diagnostics;
using System.Security.Cryptography;

namespace BeautyGit.Core;

public readonly record struct UpdateProgress(long Received, long Total, double BytesPerSecond)
{
    public int Percent => Total == 0 ? 0 : (int)(Received * 100 / Total);
    public bool Verifying => Received == Total && Total > 0;
}

public sealed class DownloadedUpdate : IDisposable
{
    internal DownloadedUpdate(ReleaseAsset asset)
    {
        Asset = asset;
        Directory.CreateDirectory(Folder);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public ReleaseAsset Asset { get; }
    public string Folder => FolderFor(Id);

    public static string FolderFor(Guid id) => Path.Combine(Path.GetTempPath(), $"BeautyGit-update-{id:N}");

    public string FilePath => Path.Combine(Folder, Asset.IsInstaller ? "BeautyGit.msi" : "BeautyGit.zip");

    public void Dispose()
    {
        try
        {
            File.Delete(FilePath);
            Directory.Delete(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class UpdateDownload(HttpClient? client = null)
{
    static readonly HttpClient Downloads = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    async Task<HttpResponseMessage> Open(string url, CancellationToken token)
    {
        var uri = new Uri(url);
        for (var hop = 0; hop < 4; hop++)
        {
            if (
                uri.Scheme != Uri.UriSchemeHttps
                || !uri.IsDefaultPort
                || uri.UserInfo.Length != 0
                || uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com")
            )
                throw new InvalidDataException(Strings.InvalidDownloadURL);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("BeautyGit");
            var response = await (client ?? Downloads).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.OK)
                return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } next)
                    throw new HttpRequestException(Strings.CannotDownloadUpdate, null, response.StatusCode);
                uri = new Uri(uri, next);
            }
        }
        throw new HttpRequestException(Strings.TooManyDownloadRedirects);
    }

    public async Task<DownloadedUpdate> Download(ReleaseAsset asset, IProgress<UpdateProgress> progress, CancellationToken token)
    {
        if (!asset.CanDownload)
            throw new InvalidDataException(Strings.MissingOrInvalidUpdateSizeOrSHA);
        using var response = await Open(asset.Url, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != asset.Size)
            throw new InvalidDataException(Strings.UpdateSizeDiffersFromTheReleaseInformation);

        var update = new DownloadedUpdate(asset);
        try
        {
            // ResponseHeadersRead only covers the HTTP headers. Bound stalls while streaming the body too.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var file = new FileStream(update.FilePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true);
            var buffer = new byte[65536];
            var clock = Stopwatch.StartNew();
            long received = 0,
                last = 0,
                lastBytes = 0;
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (count == 0)
                    break;
                received += count;
                if (received > asset.Size)
                    throw new InvalidDataException(Strings.UpdateSizeDiffersFromTheReleaseInformation);
                await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                var now = clock.ElapsedMilliseconds;
                if (now - last >= 200 && received < asset.Size)
                {
                    progress.Report(new(received, asset.Size, (received - lastBytes) * 1000d / (now - last)));
                    (last, lastBytes) = (now, received);
                }
            }
            if (received != asset.Size)
                throw new InvalidDataException(Strings.IncompleteUpdateDownload);
            progress.Report(new(received, asset.Size, 0));
            file.Position = 0;
            var digest = Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
            if (!digest.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Strings.UpdateSHA256VerificationFailed);
            token.ThrowIfCancellationRequested();
            return update;
        }
        catch
        {
            update.Dispose();
            throw;
        }
    }
}
