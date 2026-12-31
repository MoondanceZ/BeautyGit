namespace BeautyGit.Core;

public sealed partial class Repository
{
    // An explicit local maintenance action. Let Git handle shared object
    // stores, graph locking and incremental updates, never touch the index.
    public async Task WriteCommitGraph(CancellationToken ct = default)
    {
        var setting = await Run(["config", "--bool", "--get", "core.commitGraph"], ct: ct, log: false);
        if (setting.Code != 1 && setting.Require().Trim() == "false")
            throw new InvalidOperationException("当前 Git 配置禁用了提交图索引。");
        var paths = Lines((await Run(["rev-parse", "--is-shallow-repository", "--path-format=absolute", "--git-path", "objects/info"], ct: ct, log: false)).Require());
        if (paths.Length != 2 || !Path.IsPathFullyQualified(paths[1]))
            throw new InvalidOperationException("Git 无法确定提交图索引目录。");
        if (paths[0] == "true")
            throw new InvalidOperationException("浅克隆仓库不支持提交图索引。");
        (await Run(["commit-graph", "write", "--reachable", "--split", "--no-progress"], ct: ct, background: true)).Require();
        if (!File.Exists(Path.Combine(paths[1], "commit-graph")) && !File.Exists(Path.Combine(paths[1], "commit-graphs", "commit-graph-chain")))
            throw new InvalidOperationException("Git 没有生成提交图索引，请检查仓库是否有可用提交。");
    }
}
