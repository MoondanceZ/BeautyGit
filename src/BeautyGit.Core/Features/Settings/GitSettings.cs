namespace BeautyGit.Core;

/// <summary>Null means there is no value at this configuration level.</summary>
public sealed record GitSettings(string? UserName = null, string? Email = null, string? AutoCrlf = null, string? SslVerify = null)
{
    internal GitSettings With(string key, string? value)
    {
        string BooleanValue() =>
            value?.ToLowerInvariant() switch
            {
                null or "on" or "yes" or "1" => "true",
                "" or "off" or "no" or "0" => "false",
                var other => other,
            };
        return key switch
        {
            "user.name" => this with { UserName = value ?? "" },
            "user.email" => this with { Email = value ?? "" },
            "core.autocrlf" => this with { AutoCrlf = BooleanValue() },
            "http.sslverify" => this with { SslVerify = BooleanValue() },
            _ => this,
        };
    }
}
