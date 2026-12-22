using MyCompany.Application.DTOs;
using MyCompany.Application.Validation;
using MyCompany.Domain.Constants;

namespace MyCompany.UnitTests;

public sealed class LoginInputValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Validate_BlankOrNullIdentifier_ReturnsLV01(string? identifier)
    {
        var result = LoginInputValidator.Validate(new LoginCommand(identifier, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.IdentifierRequired], result.Errors["identifier"]);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("a$")]
    [InlineData("  ab  ")]
    public void Validate_UsernameBelowMinimumLength_ReturnsLV14BeforeFormatCheck(string identifier)
    {
        var result = LoginInputValidator.Validate(new LoginCommand(identifier, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.UsernameTooShort], result.Errors["identifier"]);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("a_1")]
    [InlineData("user-name.01")]
    [InlineData("  abc  ")]
    public void Validate_ValidUsernameAtOrAboveMinLength_Passes(string identifier)
    {
        var result = LoginInputValidator.Validate(new LoginCommand(identifier, "ValidPass1!", false));

        Assert.True(result.IsValid);
        Assert.False(result.IsEmail);
        Assert.Equal(identifier.Trim(), result.TrimmedIdentifier);
    }

    [Fact]
    public void Validate_UsernameAtExactMaxLength50_Passes()
    {
        string username50 = new('a', 50);
        var result = LoginInputValidator.Validate(new LoginCommand($"  {username50}  ", "ValidPass1!", false));

        Assert.True(result.IsValid);
        Assert.Equal(username50, result.TrimmedIdentifier);
    }

    [Theory]
    [InlineData(51, 'a')]
    [InlineData(51, '$')]
    public void Validate_UsernameAboveMaxLength50_ReturnsLV04BeforeFormatCheck(int length, char ch)
    {
        string username = new(ch, length);
        var result = LoginInputValidator.Validate(new LoginCommand(username, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.UsernameTooLong], result.Errors["identifier"]);
    }

    [Theory]
    [InlineData("user name")]
    [InlineData("user$name")]
    [InlineData("user!1")]
    [InlineData("üsername")]
    public void Validate_UsernameWithDisallowedCharacters_ReturnsLV03(string identifier)
    {
        var result = LoginInputValidator.Validate(new LoginCommand(identifier, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.UsernameInvalidCharacters], result.Errors["identifier"]);
    }

    [Theory]
    [InlineData("@")]
    [InlineData("user@")]
    [InlineData("@example.com")]
    [InlineData("user@domain")]
    [InlineData("user@domain..com")]
    [InlineData("user@.example.com")]
    [InlineData("user@example.com.")]
    [InlineData(".user@example.com")]
    [InlineData("user.@example.com")]
    [InlineData("us..er@example.com")]
    [InlineData("user name@example.com")]
    [InlineData("user@@example.com")]
    [InlineData("üser@example.com")]
    [InlineData("user@example.12")]
    [InlineData("user@-example.com")]
    public void Validate_EmailCandidateWithInvalidSyntax_ReturnsLV02WithoutUsernameFallback(string email)
    {
        var result = LoginInputValidator.Validate(new LoginCommand(email, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.True(result.IsEmail);
        Assert.Equal([AuthConstants.Messages.EmailInvalid], result.Errors["identifier"]);
    }

    [Fact]
    public void Validate_ValidAsciiEmailAtExactMaxLength254_Passes()
    {
        // 64 + 1 ('@') + 189 = 254 chars
        string local = new('a', 64);
        string domain = $"{new string('b', 60)}.{new string('c', 60)}.{new string('d', 63)}.com";
        string email = $"{local}@{domain}";
        Assert.Equal(254, email.Length);

        var result = LoginInputValidator.Validate(new LoginCommand($" {email} ", "ValidPass1!", false));

        Assert.True(result.IsValid);
        Assert.True(result.IsEmail);
        Assert.Equal(email, result.TrimmedIdentifier);
    }

    [Fact]
    public void Validate_EmailCandidateExceeding254Chars_ReturnsLV15EvenWithFormatError()
    {
        string overlengthInvalidEmail = $"{new string('a', 246)}@@invalid";
        Assert.Equal(255, overlengthInvalidEmail.Length);

        var result = LoginInputValidator.Validate(new LoginCommand(overlengthInvalidEmail, "ValidPass1!", false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.EmailTooLong], result.Errors["identifier"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Validate_NullOrEmptyPassword_ReturnsLV05(string? password)
    {
        var result = LoginInputValidator.Validate(new LoginCommand("validuser", password, false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.PasswordRequired], result.Errors["password"]);
    }

    [Fact]
    public void Validate_WhitespaceOnlyPassword_IsPreservedAndAccepted()
    {
        const string spaces = "   ";
        var result = LoginInputValidator.Validate(new LoginCommand("validuser", spaces, false));

        Assert.True(result.IsValid);
        Assert.Equal(spaces, result.Password);
    }

    [Fact]
    public void Validate_PasswordWith128SupplementaryUnicodeCodePoints_Passes()
    {
        // 128 emoji characters = 256 UTF-16 code units, 128 Unicode code points
        string password = string.Concat(Enumerable.Repeat("😀", 128));
        Assert.Equal(256, password.Length);

        var result = LoginInputValidator.Validate(new LoginCommand("validuser", password, false));

        Assert.True(result.IsValid);
        Assert.Equal(password, result.Password);
    }

    [Fact]
    public void Validate_PasswordWith129SupplementaryUnicodeCodePoints_ReturnsLV06()
    {
        string password = string.Concat(Enumerable.Repeat("😀", 129));

        var result = LoginInputValidator.Validate(new LoginCommand("validuser", password, false));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.PasswordTooLong], result.Errors["password"]);
    }

    [Fact]
    public void Validate_InvalidRememberMe_ReturnsLV07()
    {
        var result = LoginInputValidator.Validate(new LoginCommand("validuser", "ValidPass1!", false, RememberMeInvalid: true));

        Assert.False(result.IsValid);
        Assert.Equal([AuthConstants.Messages.RememberMeInvalid], result.Errors["rememberMe"]);
    }
}
