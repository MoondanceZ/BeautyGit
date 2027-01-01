namespace BeautyGit.Core;

internal static class BuiltInCommitTemplates
{
    // Frozen legacy profile values, including the old Chinese-only single-line template.
    // Do not translate these sentinels. Current names and prompts come from Strings.
    static readonly CommitTemplate[] Presets =
    [
        new(
            "规范提交",
            """
            根据暂存差异，用{{language}}写一条 Conventional Commits 提交说明。
            首行采用 type(scope): 摘要。类型从 feat、fix、refactor、perf、docs、test、build、ci、chore 中选择。范围不明确时省略括号。
            必要时空一行，补充具体变化。
            只输出提交说明，不加引号或代码围栏。不要编造动机、测试结果或议题编号。

            分支 {{branch}}
            文件 {{files}}
            暂存差异
            {{diff}}
            """
        )
        {
            Id = "conventional",
        },
        new(
            "中文单行",
            """
            用简体中文写一行 Git 提交说明，优先说明用户能感知的主要变化。
            用“新增”“修复”“优化”“调整”或“移除”等具体动词开头。保留必要的技术名词。
            不写类型前缀、分支名、句号、列表或额外解释。只描述差异能证实的内容。

            文件 {{files}}
            暂存差异
            {{diff}}
            """
        )
        {
            Id = "chinese-single",
        },
        new(
            "详细说明",
            """
            请用{{language}}写一条便于代码审查的 Git 提交说明。
            第一行概括这次改动的目的。空一行后分条说明关键改动及其直接影响。
            若差异能证明存在不兼容变更，再单独说明迁移办法。不要推测需求背景、测试结果或问题编号。
            只输出可直接提交的文本，不加代码围栏。

            分支 {{branch}}
            文件 {{files}}
            暂存差异
            {{diff}}
            """
        )
        {
            Id = "detailed",
        },
    ];

    internal static List<CommitTemplate> Defaults() => [.. Presets];

    internal static CommitTemplate? Find(string id) => Array.Find(Presets, t => t.Id == id);
}
