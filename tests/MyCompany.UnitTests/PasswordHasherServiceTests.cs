using MyCompany.Infrastructure.Security;

namespace MyCompany.UnitTests;

public sealed class PasswordHasherServiceTests
{
    private readonly PasswordHasherService _sut = new();

    [Fact]
    public void HashAndVerify_PreservesCaseSpacesAndUnicode()
    {
        const string password = "  PässWörd 🔐 Exact Spaces  ";
        string hash = _sut.HashPassword(password);

        Assert.True(_sut.VerifyPassword(hash, password));
        Assert.False(_sut.VerifyPassword(hash, password.Trim()));
        Assert.False(_sut.VerifyPassword(hash, password.ToLowerInvariant()));
    }

    [Fact]
    public void HashAndVerify_Supports128SupplementaryUnicodeCodePointsWithoutTruncation()
    {
        string p128 = string.Concat(Enumerable.Repeat("🔐", 127)) + "A";
        string p128DifferentTail = string.Concat(Enumerable.Repeat("🔐", 127)) + "B";
        string hash = _sut.HashPassword(p128);

        Assert.True(_sut.VerifyPassword(hash, p128));
        Assert.False(_sut.VerifyPassword(hash, p128DifferentTail));
    }

    [Fact]
    public void VerifyPassword_AcceptsLegacyShortPassword()
    {
        const string legacyShort = "a";
        string hash = _sut.HashPassword(legacyShort);

        Assert.True(_sut.VerifyPassword(hash, legacyShort));
    }

    [Fact]
    public void VerifyDummyPassword_DoesNotThrow()
    {
        _sut.VerifyDummyPassword("any-password");
        _sut.VerifyDummyPassword(string.Empty);
    }
}
