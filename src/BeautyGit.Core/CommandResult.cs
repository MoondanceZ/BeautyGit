namespace BeautyGit.Core;

public sealed record CommandResult(int Code, string Output, string Error)
{
    public string Require()
    {
        if (Code != 0) throw new InvalidOperationException(
            string.IsNullOrWhiteSpace(Error) ? (string.IsNullOrWhiteSpace(Output) ? $"命令退出码 {Code}" : Output.Trim()) : Error.Trim());
        return Output;
    }
}
