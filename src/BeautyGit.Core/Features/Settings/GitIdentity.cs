namespace BeautyGit.Core;

// Global identity is shared with other Git clients. Never copy a repository's
// effective identity (which can include conditional overrides) into this scope.
public sealed record GitIdentity(string? UserName = null, string? Email = null)
{
    public void Validate(GitIdentity original)
    {
        if (UserName != original.UserName && UserName != null && (string.IsNullOrWhiteSpace(UserName) || UserName.Any(char.IsControl)))
            throw new ArgumentException(Strings.EnterAValidCommitAuthorName);
        if (
            Email != original.Email
            && Email is { } address
            && (
                address.IndexOf('@') <= 0
                || address.EndsWith('@')
                || address.IndexOf('@') != address.LastIndexOf('@')
                || address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            )
        )
            throw new ArgumentException(Strings.EnterAValidEmailAddress);
    }

    public static async Task<GitIdentity> ReadGlobal(CancellationToken ct = default, string? gitPath = null)
    {
        var executable = gitPath == null ? GitInstallation.Executable : GitInstallation.Resolve(gitPath);
        var result = await Runner.Run(Environment.CurrentDirectory, executable, ["config", "--global", "--no-includes", "--null", "--get-regexp", @"^user\.(name|email)$"], ct: ct);
        if (result.Code == 1 && result.Error.Length == 0)
            return new();
        string? name = null,
            email = null;
        foreach (var pair in result.Require().Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('\n');
            var value = separator < 0 ? "" : pair[(separator + 1)..];
            switch (separator < 0 ? pair : pair[..separator])
            {
                case "user.name":
                    name = value;
                    break;
                case "user.email":
                    email = value;
                    break;
            }
        }
        return new(name, email);
    }

    static async Task Write(string key, string? value, CancellationToken ct)
    {
        // Plain set/unset deliberately reject duplicate keys instead of replacing all values.
        string[] args = value == null ? ["config", "--global", "--unset", key] : ["config", "--global", key, value];
        (await Runner.Run(Environment.CurrentDirectory, GitInstallation.Executable, args, ct: ct)).Require();
    }

    public static async Task SaveGlobal(GitIdentity original, GitIdentity next, CancellationToken ct = default)
    {
        if (original == next)
            return;
        next.Validate(original);
        if (await ReadGlobal(ct) != original)
            throw new InvalidOperationException(Strings.GlobalGitIdentityChangedReopenSettingsBefore);
        var nameChanged = original.UserName != next.UserName;
        if (nameChanged)
            await Write("user.name", next.UserName, ct);
        if (original.Email == next.Email)
            return;
        try
        {
            await Write("user.email", next.Email, ct);
        }
        catch (Exception failure) when (nameChanged)
        {
            if ((await ReadGlobal()).UserName != next.UserName)
                throw new InvalidOperationException(Strings.AnotherProgramChangedTheGlobalUserName, failure);
            await Write("user.name", original.UserName, CancellationToken.None);
            throw;
        }
    }
}
