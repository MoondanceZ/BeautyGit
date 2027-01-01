using System.Globalization;
using AwAUI.Imaging;

namespace BeautyGit;

public sealed partial class MainPage
{
    AvatarCache avatarCache = new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(SettingsPath))!, "avatars"), DecodePhoto);
    readonly Dictionary<string, (ImageSource? Source, DateTime Expires)> photos = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> loadingPhotos = new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? photoRequests;

    static byte[] DecodePhoto(byte[] bytes)
    {
        try
        {
            if (ImageDecoder.DetectFormat(bytes) is not (ImageFormat.Jpeg or ImageFormat.Png or ImageFormat.WebP or ImageFormat.Gif))
                throw new InvalidDataException();
            using var bitmap = ImageDecoder.Decode(bytes, 256 * 256);
            if (bitmap.Width != bitmap.Height)
                throw new InvalidDataException();
            return PngCodec.Encode(bitmap);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException(Strings.InvalidAvatarImage, ex);
        }
    }

    void ResetPhotos()
    {
        photoRequests?.Cancel();
        photoRequests?.Dispose();
        photoRequests = null;
        loadingPhotos.Clear();
        photos.Clear();
    }

    async Task LoadPhoto(string key, string name, string mail, CancellationToken token)
    {
        AvatarPhoto? photo = null;
        var provider = new AvatarProvider(prefs.AvatarSource, prefs.AvatarStyle, prefs.AvatarUrls);
        var days = prefs.AvatarCacheDays;
        try
        {
            photo = await Task.Run(() => avatarCache.Read(provider, name, mail, days, token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or IOException or InvalidDataException)
        {
            // Offline and missing photos keep the selected local fallback.
        }
        if (token.IsCancellationRequested || !IsMounted)
            return;
        loadingPhotos.Remove(key);
        if (photos.Count >= 256)
            photos.Remove(photos.Keys.First());
        photos[key] = photo == null ? (null, DateTime.UtcNow.AddMinutes(10)) : (ImageSource.FromBytes(photo.Png), photo.ExpiresUtc);
        if (!home && page == "history" && !InPreferences)
            Invalidate();
    }

    ImageSource? Photo(string name, string mail)
    {
        if (prefs.AvatarSource == AvatarSource.None || string.IsNullOrWhiteSpace(mail))
            return null;
        mail = mail.Trim();
        var key = prefs.AvatarSource == AvatarSource.Custom ? mail + "\0" + name : mail;
        if (photos.TryGetValue(key, out var entry) && entry.Expires > DateTime.UtcNow)
            return entry.Source;
        if (loadingPhotos.Count < 64 && loadingPhotos.Add(key))
        {
            photoRequests ??= CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = LoadPhoto(key, name, mail, photoRequests.Token);
        }
        return null;
    }

    static readonly Dictionary<(AvatarStyle, int), SvgDocument> localFaces = [];

    // No account lookup is needed for the preview, offline mode or a failed provider.
    static SvgDocument LocalFace(AvatarStyle style, int code)
    {
        if (localFaces.TryGetValue((style, code), out var face))
            return face;
        var color = Colors[code % Colors.Length];
        string Grid()
        {
            var blocks = new System.Text.StringBuilder();
            for (var y = 0; y < 5; y++)
            for (var x = 0; x < 5; x++)
                if ((x == 2 && y == 2) || ((code >> (3 * y + Math.Min(x, 4 - x))) & 1) != 0)
                    blocks.Append($"M{2 + x * 4} {2 + y * 4}h4v4h-4z");
            return $"<path d='{blocks}'/>";
        }
        var eyes = $"<circle cx='8' cy='{10 + code % 3}' r='2' fill='white'/><circle cx='16' cy='{10 + code % 3}' r='2' fill='white'/>";
        var smile = "<path d='M9 16q3 3 6 0' fill='none' stroke='white' stroke-width='1.6' stroke-linecap='round'/>";
        var body = style switch
        {
            AvatarStyle.MonsterId => "<path d='M4 9 2 2l7 3q3-1 6 0l7-3-2 7q6 13-8 13T4 9Z'/>" + eyes + smile,
            AvatarStyle.Wavatar => $"<ellipse cx='12' cy='12' rx='{9 + code % 2}' ry='11'/>" + eyes + smile + "<path d='M3 8Q5-2 16 2l5 6-8-3-4 2V5Z' fill='#35445f'/>",
            AvatarStyle.Identicon => Grid(),
            AvatarStyle.Retro => "<path d='M5 2h3v3H5zm11 0h3v3h-3zM5 5h14v3h3v3h2v6h-3v-3h-2v5h-3v-2H8v2H5v-5H3v3H0v-6h2V8h3zM3 19h5v3H3zm13 0h5v3h-5z'/>"
                + "<path fill='white' d='M6 9h3v3H6zm9 0h3v3h-3z'/>",
            _ => "<rect x='2' y='5' width='20' height='17' rx='4'/><path d='M11 2h2v4h-2zM0 10h2v6H0zm22 0h2v6h-2z'/><circle cx='12' cy='2' r='2'/>"
                + eyes
                + "<rect x='8' y='16' width='8' height='2' rx='1' fill='white'/>",
        };
        if (localFaces.Count >= 256)
            localFaces.Remove(localFaces.Keys.First());
        return localFaces[(style, code)] = SvgDocument.Parse($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='{color}'>{body}</svg>");
    }

    static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return "?";
        var first = StringInfo.GetNextTextElement(parts[0]);
        return (parts.Length > 1 ? first + StringInfo.GetNextTextElement(parts[^1]) : first).ToUpperInvariant();
    }

    static Node AuthorBadge(string name, string mail, int size, AvatarStyle style, ImageSource? image = null)
    {
        var code = 0;
        foreach (var c in mail.Length > 0 ? mail : name)
            code = unchecked(code * 31 + char.ToLowerInvariant(c)) & int.MaxValue;
        var cls = "avatar" + (size > 22 ? " largeAvatar" : "");
        if (image != null)
            return Box(
                cls + " authorPhoto",
                new Image
                {
                    Source = image,
                    Alt = name,
                    Width = size,
                    Height = size,
                }
            );
        var iconSize = size > 22 ? 25 : 15;
        var content = style == AvatarStyle.Initials ? T(Initials(name), "medium") : Icon(LocalFace(style, code), iconSize);
        return Box(cls + " hue" + code % Colors.Length, content);
    }

    Node Avatar(Revision r, int size) => AuthorBadge(r.Author, r.Mail, size, prefs.AvatarStyle, Photo(r.Author, r.Mail));
}
