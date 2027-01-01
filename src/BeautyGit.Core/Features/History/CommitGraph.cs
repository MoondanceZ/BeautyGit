namespace BeautyGit.Core;

public sealed partial class Repository
{
    // An explicit local maintenance action. Let Git handle shared object
    // stores, graph locking and incremental updates, never touch the index.
    public async Task WriteCommitGraph(CancellationToken ct = default)
    {
        var setting = await Run(["config", "--bool", "--get", "core.commitGraph"], ct: ct, log: false);
        if (setting.Code != 1 && setting.Require().Trim() == "false")
            throw new InvalidOperationException(Strings.CommitGraphIsDisabledInGitSettings);
        var paths = Lines((await Run(["rev-parse", "--is-shallow-repository", "--path-format=absolute", "--git-path", "objects/info"], ct: ct, log: false)).Require());
        if (paths.Length != 2 || !Path.IsPathFullyQualified(paths[1]))
            throw new InvalidOperationException(Strings.GitCannotLocateTheCommitGraphDirectory);
        if (paths[0] == "true")
            throw new InvalidOperationException(Strings.CommitGraphIsUnavailableInShallowClones);
        (await Run(["commit-graph", "write", "--reachable", "--split", "--no-progress"], ct: ct, background: true)).Require();
        if (!File.Exists(Path.Combine(paths[1], "commit-graph")) && !File.Exists(Path.Combine(paths[1], "commit-graphs", "commit-graph-chain")))
            throw new InvalidOperationException(Strings.GitDidNotCreateACommitGraph);
    }
}
