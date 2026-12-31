namespace BeautyGit.Core;

public static class FileIconCatalog
{
    public static string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "file";
        var name = Path.GetFileName(path.TrimEnd('/', '\\'));
        if (name.Length == 0)
            return "file";
        var lower = name.ToLowerInvariant();

        // 1. Special filenames and dotfiles
        if (lower is ".gitignore" or ".gitattributes" or ".gitmodules" or ".gitkeep" or ".mailmap" or "git-rebase-todo")
            return "git";
        if (lower == ".editorconfig")
            return "editorconfig";
        if (lower.StartsWith('.') && lower.EndsWith("ignore", StringComparison.Ordinal))
            return "ignore";
        if (
            lower is "dockerfile" or "containerfile"
            || lower.StartsWith("dockerfile.", StringComparison.Ordinal)
            || lower.StartsWith("docker-compose", StringComparison.Ordinal)
            || lower.StartsWith("compose.", StringComparison.Ordinal) && (lower.EndsWith(".yml", StringComparison.Ordinal) || lower.EndsWith(".yaml", StringComparison.Ordinal))
        )
            return "docker";
        if (
            lower
            is "package-lock.json"
                or "pnpm-lock.yaml"
                or "yarn.lock"
                or "cargo.lock"
                or "packages.lock.json"
                or "poetry.lock"
                or "composer.lock"
                or "gemfile.lock"
                or "flake.lock"
        )
            return "lock";
        if (lower is "license" or "copying" or "notice" || lower.StartsWith("license.", StringComparison.Ordinal) || lower.StartsWith("copying.", StringComparison.Ordinal))
            return "license";
        if (lower is ".env" || lower.StartsWith(".env.", StringComparison.Ordinal))
            return "config";
        if (lower is "makefile" or "gnumakefile")
            return "msbuild";
        if (lower == "cmakelists.txt")
            return "cmake";

        // 2. Images
        if (ImageFiles.IsRasterImage(name))
            return "image";

        var ext = Path.GetExtension(lower);
        if (ext.Length == 0)
            return "file";

        // 3. Explicit rich non-language file extensions
        var mapped = ext switch
        {
            ".svg" => "svg",
            ".ico" or ".icns" => "image",
            ".json" or ".jsonc" or ".json5" or ".jsonl" or ".ndjson" or ".geojson" => "json",
            ".md" or ".mdx" or ".markdown" => "markdown",
            ".yml" or ".yaml" => "yaml",
            ".toml" => "toml",
            ".props" or ".targets" or ".wixproj" or ".wxs" or ".wxl" or ".nuspec" or ".msbuildproj" => "msbuild",
            ".dotsettings" or ".config" or ".ini" or ".cfg" or ".conf" or ".properties" or ".editorconfig" or ".npmrc" or ".yarnrc" or ".nvmrc" => "config",
            ".xml" or ".xaml" or ".axaml" or ".xsd" or ".xsl" or ".xslt" or ".manifest" or ".plist" or ".resx" or ".dtd" or ".csproj.user" => "xml",
            ".exe" or ".msi" or ".msix" or ".appx" or ".com" => "exe",
            ".dll" or ".so" or ".dylib" or ".lib" or ".a" or ".pdb" or ".nupkg" or ".snupkg" => "lib",
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" or ".bz2" or ".xz" or ".zst" or ".jar" or ".war" => "archive",
            ".pdf" => "pdf",
            ".doc" or ".docx" or ".rtf" or ".odt" => "doc",
            ".xls" or ".xlsx" or ".csv" or ".tsv" or ".ods" => "sheet",
            ".ppt" or ".pptx" or ".odp" => "ppt",
            ".pem" or ".crt" or ".cer" or ".key" or ".pfx" or ".p12" or ".pub" or ".jks" => "key",
            ".lock" => "lock",
            ".ttf" or ".otf" or ".woff" or ".woff2" or ".eot" => "font",
            ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" or ".aac" => "audio",
            ".mp4" or ".webm" or ".mkv" or ".avi" or ".mov" => "video",
            ".patch" or ".diff" => "patch",
            ".txt" or ".log" or ".rst" or ".adoc" => "text",
            _ => null,
        };
        if (mapped != null)
            return mapped;

        // 4. Programming languages & solutions from TechnologyDetector (Devicon)
        if (ext.Length <= 12)
        {
            var tech = TechnologyDetector.Analyze(["file" + ext]).Icon;
            if (tech != "repo")
                return "tech:" + tech;
        }

        // 5. Fallback for other *rc dotfiles (e.g. .prettierrc, .eslintrc)
        if (lower.StartsWith('.') && lower.EndsWith("rc", StringComparison.Ordinal))
            return "config";

        return "text";
    }
}
