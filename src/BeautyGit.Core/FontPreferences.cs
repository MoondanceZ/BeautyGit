namespace BeautyGit.Core;

public enum CodeSpacing
{
    Standard,
    Compact,
    Relaxed,
}

public sealed record FontPreferences(string UiFamily = "", int UiSize = 14, string CodeFamily = "", int CodeSize = 13, CodeSpacing Spacing = CodeSpacing.Standard)
{
    public const int MinUiSize = 12,
        MaxUiSize = 16,
        MinCodeSize = 11,
        MaxCodeSize = 22;

    public FontPreferences Normalize() =>
        this with
        {
            UiFamily = UiFamily?.Trim() ?? "",
            CodeFamily = CodeFamily?.Trim() ?? "",
            UiSize = UiSize is >= MinUiSize and <= MaxUiSize ? UiSize : 14,
            CodeSize = CodeSize is >= MinCodeSize and <= MaxCodeSize ? CodeSize : 13,
            Spacing = Enum.IsDefined(Spacing) ? Spacing : CodeSpacing.Standard,
        };
}
