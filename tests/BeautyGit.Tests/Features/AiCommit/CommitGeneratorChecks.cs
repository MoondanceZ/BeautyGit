using System.Net;
using System.Text.Json;
using BeautyGit.Core;

static class CommitGeneratorChecks
{
    public static async Task Run(Action<bool, string> test)
    {
        var api = new CatalogApi();
        using var http = new HttpClient(api);
        var generator = new CommitGenerator(http);
        test(CommitGenerator.Providers.SequenceEqual(["API", "Codex CLI", "Antigravity CLI"]), "provider labels use API, Codex CLI and Antigravity CLI");
        var prefs = new Preferences { ApiBase = "https://example.invalid/custom/v1/chat/completions/" };
        const string key = "session-key";
        foreach (var provider in new[] { 0, 1, 2 })
        {
            var address =
                provider == 0 ? prefs.ApiBase
                : provider == 1 ? prefs.Codex
                : prefs.Agy;
            CommitGenerator.ValidateService(provider, address, "");
        }
        test(api.Requests == 0, "validating service settings before choosing a model sends no request");
        var unsafeEndpoint = false;
        try
        {
            CommitGenerator.ValidateService(0, "http://example.invalid/v1", "");
        }
        catch (ArgumentException)
        {
            unsafeEndpoint = true;
        }
        test(unsafeEndpoint, "saving an address without a model still validates the endpoint");
        var models = await generator.ListModels(0, prefs.ApiBase, key, default);
        test(models.SequenceEqual(["service/beta", "alpha"]) && prefs.Model == "", "API catalog keeps IDs, removes duplicates and leaves selection empty");
        test(api.Requests == 1 && api.Model == null, "Fetching the catalog sends no prompt");
        foreach (var provider in new[] { 0, 1, 2 })
        {
            prefs.Provider = provider;
            var blocked = false;
            try
            {
                await generator.Generate(prefs, "draft", key, default);
            }
            catch (ArgumentException ex)
            {
                blocked = ex.Message.Contains("模型");
            }
            test(blocked && api.Requests == 1, "Explicit model required for " + CommitGenerator.Providers[provider]);
        }
        prefs.Provider = 0;
        prefs.Model = "  private/model:rc1  ";
        const string prompt = "提交说明\n包含 \"引号\"、\\ 和 🚀";
        string draft;
        using (var trace = new ExecutionTrace())
        {
            draft = await generator.Generate(prefs, prompt, key, default);
            var log = string.Join('\n', trace.Lines());
            test(
                log.Contains("POST /chat/completions · private/model:rc1") && !log.Contains(key) && !log.Contains("提交说明") && !log.Contains("example.invalid"),
                "AI progress only reports model and phases"
            );
        }
        test(api.Model == "private/model:rc1" && draft == "done", "Manual API model need not be in the fetched list");
        test(api.Role == "user" && api.Prompt == prompt, "chat request preserves role and multiline prompt without reflection");
        api.Reply = new string('长', 200) + "\n\n详细说明";
        foreach (var template in prefs.Templates)
        {
            var expanded = template.Expand("main", ["App.cs"], "+example", "简体中文");
            var result = await generator.Generate(prefs, expanded, key, default);
            test(
                api.Prompt == expanded && !expanded.Contains("不超过") && !expanded.Contains("以内") && result == api.Reply,
                $"preset {template.Name} sends no character limit and preserves a long reply"
            );
        }
        test(
            CommitGenerator
                .ReadModels(1, """{"models":[{"slug":"hidden","visibility":"hide"},{"slug":"real","visibility":"list","display_name":"Label"},{"slug":"other"}]}""")
                .SequenceEqual(["real", "other"]),
            "Codex catalog uses visible slugs"
        );
        test(
            CommitGenerator.ReadModels(2, "Fetching available models...\r\none\tFirst model\r\ntwo\tSecond\r\none\tFirst model\r\n").SequenceEqual(["one", "two"]),
            "agy catalog uses model IDs"
        );
        foreach (var body in new[] { "{}", """{"data":[]}""", "not json" })
        {
            api.Response = body;
            var empty = false;
            try
            {
                await generator.ListModels(0, "https://example.invalid/custom/v1/", key, default);
            }
            catch (InvalidDataException)
            {
                empty = true;
            }
            test(empty && prefs.Model.Trim() == api.Model, "Missing or malformed catalog preserves manual model");
        }
        var count = api.Requests;
        var refused = false;
        try
        {
            await generator.ListModels(0, "http://example.invalid/v1", key, default);
        }
        catch (ArgumentException)
        {
            refused = true;
        }
        test(refused && api.Requests == count, "Catalog uses the same endpoint policy as generation");
        api.Status = HttpStatusCode.Unauthorized;
        var failed = false;
        try
        {
            await generator.ListModels(0, prefs.ApiBase, key, default);
        }
        catch (InvalidOperationException e)
        {
            failed = e.Message.Contains("401") && !e.Message.Contains(key);
        }
        test(failed, "Catalog authentication error is safe to display");
    }

    sealed class CatalogApi : HttpMessageHandler
    {
        public int Requests;
        public string? Model;
        public string? Role,
            Prompt;
        public string Reply = "done";
        public string Response = """{"data":[{"id":"service/beta"},{"id":"  "},{"id":"alpha"},{"id":"alpha"},{"id":null},{}]}""";
        public HttpStatusCode Status = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Requests++;
            if (req.Headers.Authorization?.ToString() != "Bearer session-key")
                throw new Exception("Wrong credentials");
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/custom/v1/models" && req.Content == null)
                return new(Status) { Content = new StringContent(Response) };
            if (req.Method != HttpMethod.Post || req.RequestUri!.AbsolutePath != "/custom/v1/chat/completions")
                throw new Exception("Unexpected request");
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            Model = doc.RootElement.GetProperty("model").GetString();
            var message = doc.RootElement.GetProperty("messages").EnumerateArray().Single();
            Role = message.GetProperty("role").GetString();
            Prompt = message.GetProperty("content").GetString();
            return new(Status) { Content = new StringContent($$$"""{"choices":[{"message":{"content":"{{{JsonEncodedText.Encode(Reply)}}}"}}]}""") };
        }
    }
}
