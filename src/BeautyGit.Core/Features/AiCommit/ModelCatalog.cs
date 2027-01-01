using System.Text.Json;

namespace BeautyGit.Core;

public sealed partial class CommitGenerator
{
    public async Task<string[]> ListModels(int provider, string address, string key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string response;
        if (provider == 0)
        {
            using var request = Request(HttpMethod.Get, ServiceEndpoint(address, "models"), key);
            using var step = ExecutionTrace.Api();
            using var result = await client.SendAsync(request, token);
            if (!result.IsSuccessStatusCode)
                throw new InvalidOperationException(Strings.CouldNotListModelsHTTPCheckThe((int)result.StatusCode));
            response = await result.Content.ReadAsStringAsync(token);
        }
        else
        {
            if (provider is not (1 or 2))
                throw new ArgumentOutOfRangeException(nameof(provider));
            var exe = CliCommand(provider, address);
            var work = Directory.CreateTempSubdirectory("BeautyGit-Models-");
            try
            {
                var result = await RunCli(work.FullName, exe, provider == 1 ? ["debug", "models"] : ["models"], null, token, 25, provider);
                if (result.Code != 0)
                    throw new InvalidOperationException(Strings.CouldNotListModelsCheckTheVersion(Providers[provider]));
                response = result.Output;
            }
            finally
            {
                work.Delete(true);
            }
        }
        try
        {
            var models = ReadModels(provider, response);
            if (models.Length != 0)
                return models;
        }
        catch (JsonException)
        { /* An API proxy or older CLI may not implement model listing. */
        }
        throw new InvalidDataException(Strings.NoModelsAvailableEnterAModelName);
    }

    public static string[] ReadModels(int provider, string response)
    {
        static string[] Clean(IEnumerable<string> ids) =>
            ids.Select(id => id.Trim()).Where(id => id.Length > 0 && !id.Any(char.IsControl)).Distinct(StringComparer.Ordinal).ToArray();
        if (provider == 2)
        {
            // agy models prints one tab-separated ID and display name per row.
            return Clean(
                response
                    .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(row => row.Split('\t', 2)[0])
                    .Where(id => !id.Any(char.IsWhiteSpace))
            );
        }
        using var doc = JsonDocument.Parse(response);
        var list = doc.RootElement;
        if (list.ValueKind == JsonValueKind.Object && !list.TryGetProperty(provider == 1 ? "models" : "data", out list))
            return [];
        if (list.ValueKind != JsonValueKind.Array)
            return [];
        List<string> names = [];
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                names.Add(entry.GetString()!);
                continue;
            }
            if (entry.ValueKind != JsonValueKind.Object)
                continue;
            if (provider == 1 && entry.TryGetProperty("visibility", out var visibility) && !visibility.ValueEquals("list"))
                continue;
            if (entry.TryGetProperty(provider == 1 ? "slug" : "id", out var id) && id.ValueKind == JsonValueKind.String)
                names.Add(id.GetString()!);
        }
        return Clean(names);
    }
}
