using System.Net;
using System.Text.Json;
using BeautyGit.Core;

static class ReleaseChecks
{
    sealed class GitHub : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Payload = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (
                request.Method != HttpMethod.Get
                || request.RequestUri?.AbsoluteUri != "https://api.github.com/repos/MoondanceZ/BeautyGit/releases/latest"
                || request.Headers.UserAgent.Count == 0
                || request.Headers.Authorization != null
            )
                throw new Exception("Unexpected update request");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Payload) });
        }
    }

    public static async Task Run(Action<bool, string> test)
    {
        var remote = new GitHub();
        using var client = new HttpClient(remote);
        var checker = new ReleaseChecker(client);
        const string releases = "https://github.com/MoondanceZ/BeautyGit/releases";
        const string msi = "BeautyGit-0.20.10-win-x64.msi";
        const string zip = "BeautyGit-0.20.10-win-x64.zip";
        const string prefix = releases + "/download/v0.20.10/";
        remote.Payload = $$"""
            {"tag_name":"v0.20.10","draft":false,"prerelease":false,"assets":[
                {"name":"{{msi}}","browser_download_url":"{{prefix}}{{msi}}","state":"uploaded"},
                {"name":"{{zip}}","browser_download_url":"{{prefix}}{{zip}}","state":"uploaded"}
            ]}
            """;
        var release = await checker.Check("v0.20.9");
        test(
            release is { IsNewer: true, Tag: "v0.20.10" }
                && release.InstallerUrl == prefix + msi
                && release.PortableUrl == prefix + zip
                && release.ReleaseUrl == releases + "/tag/v0.20.10",
            "latest release compares numeric versions and selects official MSI and ZIP"
        );
        test(
            await checker.Check("v0.20.10.0+build") is { IsNewer: false } && await checker.Check("v0.21.0") is { IsNewer: false },
            "no update or downgrade for equal or newer installation"
        );
        test(await checker.Check("v0.20.10-rc.2") is { IsNewer: true }, "stable release supersedes its preview");
        remote.Payload = remote.Payload.Replace(prefix + msi, "https://example.invalid/" + msi).Replace(prefix + zip, prefix + "other.zip");
        test(await checker.Check("v0.20.8") is { IsNewer: true, PortableUrl: null, InstallerUrl: null }, "untrusted or unrelated download links are never offered");
        remote.Payload = """{"tag_name":"v1.0.0.1","draft":false,"prerelease":false,"assets":[]}""";
        test(await checker.Check("1.0.0") is { IsNewer: true, PortableUrl: null, InstallerUrl: null }, "four-part release without packages can still show the release page");
        remote.Payload = """{"tag_name":"v1.1.0","draft":true,"prerelease":false}""";
        test(await checker.Check("v1.0.0") == null, "draft update skipped");
        remote.Payload = """{"tag_name":"v1.1.0-rc.1","draft":false,"prerelease":true}""";
        test(await checker.Check("v1.0.0") == null, "prerelease update skipped");
        async Task<bool> Throws<T>()
            where T : Exception
        {
            try
            {
                await checker.Check("v1.0.0");
                return false;
            }
            catch (T)
            {
                return true;
            }
        }
        remote.Payload = """{"tag_name":"v1.0.1/../../other","draft":false,"prerelease":false}""";
        test(await Throws<InvalidDataException>(), "invalid release tag cannot change the URL path");
        remote.Payload = "not json";
        test(await Throws<JsonException>(), "invalid response is an error rather than up to date");
        remote.Status = HttpStatusCode.NotFound;
        test(await checker.Check("v1.0.0") == null, "no published release yet");
        remote.Status = HttpStatusCode.TooManyRequests;
        test(await Throws<HttpRequestException>(), "rate limit is reported");
        remote.Status = HttpStatusCode.BadGateway;
        test(await Throws<HttpRequestException>(), "GitHub service failure is reported");
    }
}
