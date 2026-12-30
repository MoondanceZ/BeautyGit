namespace BeautyGit.Core;

public sealed record AvatarPhoto(byte[] Png, DateTime ExpiresUtc);

// Disk and network work happens off the UI thread. Cache entries are scoped to
// the actual URL chain, so a change of provider never reuses the previous photo.
public sealed class AvatarCache(string directory, Func<byte[], byte[]> decode, HttpClient? client = null)
{
    const int MaxBytes = 256 * 1024;
    static readonly HttpClient Images = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = MaxBytes,
    };
    readonly SemaphoreSlim requests = new(4);
    readonly object files = new();
    DateTime lastCleanup;
    int retention;

    async Task<byte[]?> Download(Uri address, CancellationToken token)
    {
        using var response = await (client ?? Images).GetAsync(address, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp" or "image/gif"))
            return null;
        var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        return bytes.Length is 0 or > MaxBytes ? null : bytes;
    }

    public async Task<AvatarPhoto?> Read(AvatarProvider provider, string name, string mail, int days, CancellationToken token)
    {
        var addresses = provider.Addresses(name, mail);
        if (addresses.Length == 0)
            return null;
        var id = AvatarProvider.Hash(string.Join("\n", addresses.Select(uri => uri.AbsoluteUri)));
        await requests.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(directory, id + ".avatar");
            days = Math.Clamp(days, 1, 365);
            try
            {
                lock (files)
                {
                    var now = DateTime.UtcNow;
                    if (retention != days || lastCleanup.Date != now.Date)
                    {
                        retention = days;
                        lastCleanup = now;
                        RemoveFiles(now.AddDays(-days));
                    }
                }
                var file = new FileInfo(path);
                if (file.Exists && file.Length is > 0 and <= MaxBytes)
                {
                    DateTime expires = file.LastWriteTimeUtc.AddDays(days);
                    if (expires > DateTime.UtcNow)
                        return new(decode(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false)), expires);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A corrupt or concurrently cleared cache entry can be fetched again.
            }

            foreach (var address in addresses)
            {
                byte[] bytes;
                AvatarPhoto photo;
                try
                {
                    if (await Download(address, token).ConfigureAwait(false) is not { } data)
                        continue;
                    bytes = data;
                    photo = new(decode(bytes), DateTime.UtcNow.AddDays(days));
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException)
                {
                    continue;
                }
                lock (files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        Directory.CreateDirectory(directory);
                        File.WriteAllBytes(path, bytes);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Read-only profiles can still display the in-memory image.
                    }
                }
                return photo;
            }
            return null;
        }
        finally
        {
            requests.Release();
        }
    }

    public void Clear()
    {
        lock (files)
            RemoveFiles(null);
    }

    void RemoveFiles(DateTime? expiredBefore)
    {
        if (!Directory.Exists(directory))
            return;
        foreach (string path in Directory.EnumerateFiles(directory, "*.avatar"))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            if (id.Length == 64 && id.All(Uri.IsHexDigit) && (expiredBefore == null || File.GetLastWriteTimeUtc(path) <= expiredBefore))
                File.Delete(path);
        }
    }
}
