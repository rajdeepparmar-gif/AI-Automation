namespace MyCompany.Application.Options;

public sealed class DevSeedOptions
{
    public const string SectionName = "DevSeed";

    public string? Username { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
}
