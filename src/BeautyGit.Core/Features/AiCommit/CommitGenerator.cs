using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public sealed partial class CommitGenerator(HttpClient client)
{
    public static readonly string[] Providers = ["API", "Codex CLI", "Antigravity CLI"];

    sealed record ChatMessage(string Role, string Content);

    sealed record ChatRequest(string Model, ChatMessage[] Messages);

    sealed record AgyMessage(string Content);

    sealed record AgyRequest(string Event, AgyMessage Message);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(ChatRequest))]
    [JsonSerializable(typeof(AgyRequest))]
    partial class RequestJson : JsonSerializerContext;

    public static void Validate(Preferences c)
    {
        switch (c.Provider)
        {
            case 0:
                Validate(0, c.ApiBase, c.Model);
                break;
            case 1:
                Validate(1, c.Codex, c.CodexModel);
                break;
            case 2:
                Validate(2, c.Agy, c.AgyModel);
                break;
            default:
                throw new ArgumentException("请选择生成方式。");
        }
    }

    public static void Validate(int provider, string address, string model)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new ArgumentException("请先选择或输入模型名称。");
        ValidateService(provider, address, model);
    }

    // A service can be configured before choosing a model. Generation always calls Validate.
    public static void ValidateService(int provider, string address, string model)
    {
        if (model.Trim().Any(char.IsControl))
            throw new ArgumentException("模型名称包含无效字符。");
        if (provider == 0)
            Endpoint(address);
        else
        {
            var exe = CliCommand(provider, address);
            if (UsesCmd(exe) && model.Trim().Length > 0 && !Regex.IsMatch(model.Trim(), @"\A[a-zA-Z0-9_.:/-]+\z"))
                throw new ArgumentException("CLI 模型名称格式无效。");
        }
    }

    public async Task<string> Generate(Preferences config, string prompt, string key, CancellationToken token)
    {
        Validate(config);
        token.ThrowIfCancellationRequested();
        var message = config.Provider == 0 ? await ViaApi(config, prompt, key, token) : await ViaCli(config, prompt, token);
        if (string.IsNullOrWhiteSpace(message))
            throw new InvalidDataException("服务未返回提交说明。");
        return message.Trim();
    }

    public static Uri Endpoint(string url) => ServiceEndpoint(url, "chat/completions");

    static Uri ServiceEndpoint(string url, string route)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("请填写 OpenAI 兼容地址。");
        if (
            !Uri.TryCreate(url.Trim().TrimEnd('/'), UriKind.Absolute, out var uri)
            || !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
        )
            throw new ArgumentException("使用 HTTPS 地址或本机回环 HTTP 地址，不要在地址中放置凭据。");
        var root = uri.AbsoluteUri.TrimEnd('/');
        const string chat = "/chat/completions";
        if (root.EndsWith(chat, StringComparison.OrdinalIgnoreCase))
            root = root[..^chat.Length];
        return new Uri(root + "/" + route);
    }

    static HttpRequestMessage Request(HttpMethod method, Uri endpoint, string key)
    {
        var req = new HttpRequestMessage(method, endpoint);
        if (!string.IsNullOrWhiteSpace(key))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        return req;
    }

    private async Task<string> ViaApi(Preferences c, string prompt, string key, CancellationToken token)
    {
        using var req = Request(HttpMethod.Post, Endpoint(c.ApiBase), key);
        var request = new ChatRequest(c.Model.Trim(), [new("user", prompt)]);
        req.Content = JsonContent.Create(request, RequestJson.Default.ChatRequest);
        using var step = ExecutionTrace.Api(request.Model);
        step?.Report("等待模型响应");
        using var res = await client.SendAsync(req, token);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"生成失败，HTTP {(int)res.StatusCode}。请核对服务地址、密钥和模型。");
        step?.Report("解析模型响应");
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync(token));
        return json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    public static string ReadAgy(string stream)
    {
        foreach (var line in stream.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith('{'))
                continue;
            using var item = JsonDocument.Parse(line);
            var root = item.RootElement;
            if (!root.TryGetProperty("event", out var kind) || kind.GetString() != "result")
                continue;
            var r = root.GetProperty("result");
            if (r.TryGetProperty("error", out var error) && !string.IsNullOrEmpty(error.GetString()))
                throw new InvalidOperationException(error.GetString());
            return r.GetProperty("response").GetString() ?? "";
        }
        throw new InvalidDataException("agy 未返回结果，请检查版本与登录状态。");
    }

    static bool UsesCmd(string exe) => OperatingSystem.IsWindows() && exe is "codex" or "codex.cmd";

    static string CliCommand(int provider, string address)
    {
        var exe = address.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(exe))
            throw new ArgumentException("请填写本地命令。");
        if (OperatingSystem.IsWindows() && !(provider == 1 ? UsesCmd(exe) : exe == "agy") && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请使用默认命令，或指定可执行文件的 .exe 路径。");
        return exe;
    }

    static Task<CommandResult> RunCli(string cwd, string exe, List<string> args, string? input, CancellationToken token, int seconds, int provider)
    {
        // The Windows codex.cmd shim only receives fixed flags and a validated model ID.
        // Keep the prompt on stdin and never put API credentials on a command line.
        if (UsesCmd(exe))
        {
            args = ["/d", "/s", "/c", exe, .. args];
            exe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        }
        return Runner.Run(cwd, exe, args, input, token, seconds, cliProvider: provider);
    }

    private static async Task<string> ViaCli(Preferences c, string prompt, CancellationToken token)
    {
        var codex = c.Provider == 1;
        var exe = CliCommand(c.Provider, codex ? c.Codex : c.Agy);
        var model = (codex ? c.CodexModel : c.AgyModel).Trim();
        var work = Directory.CreateTempSubdirectory("BeautyGit-Generate-");
        try
        {
            List<string> args = codex
                ? ["exec", "--ephemeral", "--skip-git-repo-check", "--sandbox", "read-only", "--color", "never", "--output-last-message", "message.txt"]
                : ["--input-format", "stream-json", "--output-format", "stream-json", "--mode", "plan", "--disable-slash-commands"];
            args.AddRange(["--model", model]);
            if (codex)
                args.Add("-");
            var input = codex ? prompt : JsonSerializer.Serialize(new AgyRequest("user", new(prompt)), RequestJson.Default.AgyRequest) + "\n";
            var result = await RunCli(work.FullName, exe, args, input, token, 180, c.Provider);
            if (result.Code != 0)
                throw new InvalidOperationException($"{Providers[c.Provider]} 退出码 {result.Code}，请检查 CLI 登录、模型和版本。");
            if (!codex)
                return ReadAgy(result.Output);
            return await File.ReadAllTextAsync(Path.Combine(work.FullName, "message.txt"), token);
        }
        finally
        {
            work.Delete(true);
        }
    }
}
