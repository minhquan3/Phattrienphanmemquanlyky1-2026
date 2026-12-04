namespace DemoMVC.Configuration;

public sealed class IdentitySeedOptions
{
    public const string SectionName = "IdentitySeed";

    public bool Enabled { get; set; }

    public string? ExpectedDatabase { get; set; }

    public string? AdminEmail { get; set; }

    public string? AdminPassword { get; set; }
}
