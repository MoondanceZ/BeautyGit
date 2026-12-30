using System.Net;
using System.Net.Http.Headers;
using BeautyGit.Core;

static class AvatarChecks
{
    sealed class Images : HttpMessageHandler
    {
        public readonly List<Uri> Requests = [];
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Type = "image/png";
        public byte[] Image = [1, 2, 3];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!);
            if (request.RequestUri!.Host == "first.invalid")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var body = new ByteArrayContent(Image);
            body.Headers.ContentType = new MediaTypeHeaderValue(Type);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = body });
        }
    }

    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        string profile = Path.Combine(dir.FullName, "avatar-settings.json");
        test(Preferences.Load(profile).AvatarSource == AvatarSource.Default, "new profiles use GitHub and Gravatar");
        File.WriteAllText(profile, "{\"AvatarSource\":0}");
        test(Preferences.Load(profile).SettingsDraft().AvatarSource == AvatarSource.None, "explicit local-only choice is preserved");
        File.WriteAllText(profile, "{\"AvatarSource\":2,\"AvatarUrls\":\"https://example.invalid/{sha256}\"}");
        test(Preferences.Load(profile) is { AvatarSource: AvatarSource.Custom, AvatarUrls: "https://example.invalid/{sha256}" }, "explicit custom provider and URL are preserved");
        File.WriteAllText(profile, "{\"Avatars\":false}");
        var original = Preferences.Load(profile);
        test(
            !original.Avatars && !original.DetailAvatars && original.AvatarSource == AvatarSource.Default && original.AvatarCacheDays == 13,
            "older profiles inherit the default provider without enabling hidden avatars"
        );
        var edit = original.SettingsDraft();
        edit.DetailAvatars = true;
        edit.AvatarStyle = AvatarStyle.Identicon;
        edit.AvatarSource = AvatarSource.Default;
        edit.AvatarCacheDays = 24;
        test(!original.DetailAvatars && original.AvatarStyle == AvatarStyle.Initials, "editing avatars leaves live preferences unchanged");
        original.SaveSettings(edit, TabSession.Empty, profile);
        test(
            Preferences.Load(profile) is { Avatars: false, DetailAvatars: true, AvatarStyle: AvatarStyle.Identicon, AvatarSource: AvatarSource.Default, AvatarCacheDays: 24 },
            "list and details settings persist independently"
        );
        File.WriteAllText(profile, "{\"AvatarSource\":99,\"AvatarStyle\":-1,\"AvatarCacheDays\":0}");
        test(
            Preferences.Load(profile) is { AvatarSource: AvatarSource.Default, AvatarStyle: AvatarStyle.Initials, AvatarCacheDays: 1 },
            "invalid avatar options fall back to the default provider and initials"
        );

        string folder = Path.Combine(dir.FullName, "avatar-cache");
        var handler = new Images();
        using var http = new HttpClient(handler);
        static byte[] Decode(byte[] bytes) => bytes is [1, 2, 3] ? bytes : throw new InvalidDataException();
        var cache = new AvatarCache(folder, Decode, http);
        var automatic = new AvatarProvider(AvatarSource.Default);
        Task<AvatarPhoto?> Load(string address) => cache.Read(automatic, "Sample", address, 13, CancellationToken.None);
        const string mail = "author@example.invalid";
        test(
            automatic.Addresses("", "123+example@users.noreply.github.com").Single().AbsoluteUri == "https://avatars.githubusercontent.com/u/123?s=96"
                && automatic.Addresses("", "octocat@users.noreply.github.com").Single().AbsolutePath == "/octocat",
            "both GitHub noreply formats select the correct GitHub avatar"
        );
        test(
            Enum.GetValues<AvatarStyle>()
                .Select(s => (automatic with { Style = s }).Addresses("", mail).Single().Query)
                .SequenceEqual(new[] { "404", "monsterid", "wavatar", "identicon", "retro", "robohash" }.Select(s => "?s=96&d=" + s + "&r=g")),
            "six styles map to Gravatar fallback behavior"
        );
        var local = new AvatarProvider(AvatarSource.None, AvatarStyle.Robohash);
        test(await cache.Read(local, "Sample", mail, 13, CancellationToken.None) == null && handler.Requests.Count == 0, "no provider, no network even with a generated style");
        test(await Load("") == null && await Load("invalid") == null && handler.Requests.Count == 0, "invalid addresses skip requests");
        var photo = await Load("  Author@Example.Invalid ");
        string id = AvatarProvider.Hash(mail);
        var uri = handler.Requests.Single();
        string path = Path.Combine(folder, AvatarProvider.Hash(uri.AbsoluteUri) + ".avatar");
        test(
            photo?.Png is [1, 2, 3]
                && id.Length == 64
                && uri.Scheme == "https"
                && uri.Host == "gravatar.com"
                && uri.AbsolutePath == "/avatar/" + id
                && uri.Query.Contains("d=404")
                && !uri.ToString().Contains('@')
                && File.Exists(path),
            "the public endpoint receives only a normalized hash and the disk key contains no email"
        );
        test(await Load(mail) != null && handler.Requests.Count == 1, "fresh disk cache avoids a second avatar lookup");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-14));
        test(await Load(mail) != null && handler.Requests.Count == 2, "expired avatar is fetched again");
        File.WriteAllBytes(path, [9, 8]);
        test(await Load(mail) != null && handler.Requests.Count == 3, "corrupt cached images are replaced");
        string old = Path.Combine(folder, AvatarProvider.Hash("old@example.invalid") + ".avatar");
        File.Copy(path, old);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-5));
        await cache.Read(automatic, "Sample", mail, 3, CancellationToken.None);
        test(!File.Exists(old) && File.Exists(path), "shortening cache retention removes stale files for other authors");
        var custom = new AvatarProvider(AvatarSource.Custom, CustomUrls: "https://first.invalid/{MD5};https://second.invalid/{name}/{sha1}/{sha256}?s={imageSize}&mail={email}");
        test(
            await cache.Read(custom, "Lin & Co", mail, 3, CancellationToken.None) != null
                && handler.Requests.Count == 5
                && handler.Requests[^2].AbsolutePath.Length == 33
                && handler.Requests.Last().AbsoluteUri.Contains("Lin%20%26%20Co")
                && handler.Requests.Last().AbsoluteUri.Contains(id + "?s=96&mail=author%40example.invalid")
                && handler.Requests.Last().Segments[2].Length == 41,
            "custom URL chain encodes authors and retries after HTTP errors"
        );
        test(Directory.GetFiles(folder, "*.avatar").Length == 2, "changing provider separates cached identities");
        foreach (var value in new[] { "", "file:///tmp/a", "https://{email}/u", "https://name:pass@test.invalid/", "https://example.invalid/{typo}" })
        {
            bool rejected = false;
            try
            {
                AvatarProvider.Validate(value);
            }
            catch (ArgumentException)
            {
                rejected = true;
            }
            test(rejected, "invalid, credential-bearing and dynamic server templates are rejected");
        }
        var other = Path.Combine(folder, "notes.avatar");
        File.WriteAllText(other, "unrelated");
        cache.Clear();
        test(!File.Exists(path) && File.Exists(other), "clear removes only BeautyGit avatar files");
        handler.Status = HttpStatusCode.NotFound;
        test(await Load(mail) == null && !File.Exists(path), "unregistered authors keep the fallback");
        handler.Status = HttpStatusCode.OK;
        handler.Type = "text/html";
        test(await Load(mail) == null && !File.Exists(path), "non-image response is not cached");
        handler.Type = "image/png";
        handler.Image = new byte[256 * 1024 + 1];
        test(await Load(mail) == null && !File.Exists(path), "oversized pictures are rejected");
    }
}
