using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public static class PromptReview
{
    static readonly Regex SensitiveName = new(
        @"(^|[\\/])(\.env($|\.)|\.npmrc$|\.pypirc$|\.netrc$|id_(rsa|dsa|ed25519|ecdsa)($|\.)|[^\\/]*(credential|secret|password|private[_-]?key|keystore)|[^\\/]*\.(pem|p12|pfx|key|jks|kdbx)$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    );
    static readonly Regex Value = new(
        """-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----|(?:password|passwd|pwd|secret|token|api[_-]?key|connectionstring|authorization)["']?\s*[:=]\s*["']?[^\s"',;]{3,}|bearer\s+[a-z0-9._-]{8,}|(?:sk-|gh[pousr]_|github_pat_|AKIA|xox[baprs]-)[a-z0-9_-]{12,}|://[^/\s:@]+:[^/\s]+@""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    );

    public static bool Suspect(string path, string diff) => SensitiveName.IsMatch(path) || Value.IsMatch(diff);
}
