using BeautyGit.Core;

static class FileIconChecks
{
    public static void Run(Action<bool, string> test)
    {
        test(FileIconCatalog.Resolve(".gitignore") == "git", "gitignore maps to git icon");
        test(FileIconCatalog.Resolve(".gitattributes") == "git", "gitattributes maps to git icon");
        test(FileIconCatalog.Resolve(".editorconfig") == "editorconfig", "editorconfig maps to editorconfig icon");
        test(
            FileIconCatalog.Resolve(".aiignore") == "ignore" && FileIconCatalog.Resolve(".claudeignore") == "ignore" && FileIconCatalog.Resolve(".tongyiignore") == "ignore",
            "custom ignore files map to ignore icon"
        );
        test(
            FileIconCatalog.Resolve("Directory.Build.props") == "msbuild" && FileIconCatalog.Resolve("installer/BeautyGit.wxs") == "msbuild",
            "MSBuild and WiX files map to msbuild icon"
        );
        test(FileIconCatalog.Resolve("global.json") == "json" && FileIconCatalog.Resolve(".csharpierrc.json") == "json", "json config files map to json icon");
        test(FileIconCatalog.Resolve("README.md") == "markdown" && FileIconCatalog.Resolve("普工招聘标准问答知识库.md") == "markdown", "markdown files map to markdown icon");
        test(
            FileIconCatalog.Resolve("Yarkool.Dinghuo.sln.DotSettings") == "config" && FileIconCatalog.Resolve(".env.production") == "config",
            "DotSettings and env files map to config icon"
        );
        test(FileIconCatalog.Resolve("WebDeployTool.exe") == "exe" && FileIconCatalog.Resolve("BeautyGit.msi") == "exe", "exe and msi map to exe icon");
        test(
            FileIconCatalog.Resolve("Yarkool.Dinghuo.sln") == "tech:sln" && FileIconCatalog.Resolve("src/App.cs") == "tech:cs",
            "solution and language files keep Devicon tech icons"
        );
        test(FileIconCatalog.Resolve(".github/workflows/release-msi.yml") == "yaml", "yaml workflow files map to yaml icon");
        test(FileIconCatalog.Resolve("Dockerfile") == "docker" && FileIconCatalog.Resolve("package-lock.json") == "lock", "Dockerfile and lockfiles map to dedicated icons");
        test(
            FileIconCatalog.Resolve("LICENSE") == "license" && FileIconCatalog.Resolve("logo.svg") == "svg" && FileIconCatalog.Resolve("photo.png") == "image",
            "license, svg, and raster image icons"
        );
    }
}
