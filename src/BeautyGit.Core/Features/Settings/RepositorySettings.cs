namespace BeautyGit.Core;

public sealed partial class Repository
{
    public async Task<(GitSettings Local, GitSettings Inherited, GitSettings Effective)> ReadGitSettings(CancellationToken ct = default)
    {
        var settings = await ReadConfiguration(ct);
        return (settings.Local, settings.Inherited, settings.Effective);
    }

    async Task<(GitSettings Local, GitSettings Inherited, GitSettings Effective, FileTools Tools)> ReadConfiguration(CancellationToken ct)
    {
        var result = await Run(
            ["config", "--show-scope", "--null", "--get-regexp", @"^(user\.(name|email)|core\.autocrlf|http\.sslverify|filter\.lfs\.(process|clean)|diff\.tool|merge\.tool)$"],
            ct: ct
        );
        if (result.Code != 1)
            result.Require(); // No matching settings is valid.
        GitSettings local = new(),
            inherited = new(),
            effective = new();
        string? diff = null,
            merge = null;
        var lfs = false;
        var fields = result.Output.Split('\0');
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            var pair = fields[i + 1].Split('\n', 2);
            var value = pair.Length == 2 ? pair[1] : null;
            switch (pair[0])
            {
                case "filter.lfs.process":
                case "filter.lfs.clean":
                    lfs |= value != null;
                    continue;
                case "diff.tool":
                    diff = value;
                    continue;
                case "merge.tool":
                    merge = value;
                    continue;
            }
            effective = effective.With(pair[0], value);
            if (fields[i] == "local")
                local = local.With(pair[0], value);
            else if (fields[i] is "system" or "global")
                inherited = inherited.With(pair[0], value);
        }
        return (local, inherited, effective, new(lfs, diff ?? merge, merge));
    }

    public async Task SaveGitSettings(GitSettings original, GitSettings next, CancellationToken ct = default)
    {
        if (original == next)
            return;
        new GitIdentity(next.UserName, next.Email).Validate(new(original.UserName, original.Email));
        if (
            next.AutoCrlf != original.AutoCrlf && next.AutoCrlf is not (null or "input" or "false" or "true")
            || next.SslVerify != original.SslVerify && next.SslVerify is not (null or "false" or "true")
        )
            throw new ArgumentException(Strings.InvalidLineEndingOrCertificateVerificationOption);
        if ((await ReadGitSettings(ct)).Local != original)
            throw new InvalidOperationException(Strings.RepositorySettingsChangedRefreshAndReopenSettings);
        async Task Set(string key, string? before, string? after)
        {
            if (before == after)
                return;
            string[] args = after == null ? ["--unset-all", key] : ["--replace-all", key, after.Trim()];
            (await Run(["config", "--local", .. args], ct: ct)).Require();
        }
        await Set("user.name", original.UserName, next.UserName);
        await Set("user.email", original.Email, next.Email);
        await Set("core.autocrlf", original.AutoCrlf, next.AutoCrlf);
        await Set("http.sslverify", original.SslVerify, next.SslVerify);
    }
}
