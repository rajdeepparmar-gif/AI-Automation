using System.Text;
using MyCompany.Application.DTOs;
using MyCompany.Domain.Constants;

namespace MyCompany.Application.Validation;

public sealed record ValidatedLoginInput(
    bool IsValid,
    string TrimmedIdentifier,
    string NormalizedIdentifier,
    bool IsEmail,
    string Password,
    bool RememberMe,
    IReadOnlyDictionary<string, string[]> Errors);

/// <summary>
/// Validates login inputs according to AUTH-001 specification order and boundaries.
/// </summary>
public static class LoginInputValidator
{
    public static ValidatedLoginInput Validate(LoginCommand command)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        string trimmedIdentifier = string.Empty;
        bool isEmail = false;

        ValidateIdentifier(command.Identifier, errors, out trimmedIdentifier, out isEmail);
        ValidatePassword(command.Password, errors);

        if (command.RememberMeInvalid)
        {
            errors["rememberMe"] = [AuthConstants.Messages.RememberMeInvalid];
        }

        if (errors.Count > 0)
        {
            return new ValidatedLoginInput(
                IsValid: false,
                TrimmedIdentifier: trimmedIdentifier,
                NormalizedIdentifier: string.Empty,
                IsEmail: isEmail,
                Password: command.Password ?? string.Empty,
                RememberMe: command.RememberMe,
                Errors: errors);
        }

        return new ValidatedLoginInput(
            IsValid: true,
            TrimmedIdentifier: trimmedIdentifier,
            NormalizedIdentifier: NormalizeIdentifier(trimmedIdentifier),
            IsEmail: isEmail,
            Password: command.Password!,
            RememberMe: command.RememberMe,
            Errors: errors);
    }

    public static string NormalizeIdentifier(string trimmedIdentifier) =>
        trimmedIdentifier.ToUpperInvariant();

    public static int CountUnicodeCodePoints(string value)
    {
        int count = 0;
        foreach (Rune _ in value.EnumerateRunes())
        {
            count++;
        }
        return count;
    }

    private static void ValidateIdentifier(
        string? rawIdentifier,
        Dictionary<string, string[]> errors,
        out string trimmed,
        out bool isEmail)
    {
        trimmed = rawIdentifier is null ? string.Empty : rawIdentifier.Trim();
        isEmail = false;

        if (trimmed.Length == 0)
        {
            errors["identifier"] = [AuthConstants.Messages.IdentifierRequired];
            return;
        }

        if (trimmed.Contains('@', StringComparison.Ordinal))
        {
            isEmail = true;
            if (trimmed.Length > AuthConstants.EmailMaxLength)
            {
                errors["identifier"] = [AuthConstants.Messages.EmailTooLong];
                return;
            }

            if (!IsValidConventionalAsciiEmail(trimmed))
            {
                errors["identifier"] = [AuthConstants.Messages.EmailInvalid];
            }

            return;
        }

        if (trimmed.Length < AuthConstants.UsernameMinLength)
        {
            errors["identifier"] = [AuthConstants.Messages.UsernameTooShort];
            return;
        }

        if (trimmed.Length > AuthConstants.UsernameMaxLength)
        {
            errors["identifier"] = [AuthConstants.Messages.UsernameTooLong];
            return;
        }

        if (!IsValidUsername(trimmed))
        {
            errors["identifier"] = [AuthConstants.Messages.UsernameInvalidCharacters];
        }
    }

    private static void ValidatePassword(string? password, Dictionary<string, string[]> errors)
    {
        // Preserve exact password without trimming, normalizing, or truncating.
        if (string.IsNullOrEmpty(password))
        {
            errors["password"] = [AuthConstants.Messages.PasswordRequired];
            return;
        }

        if (CountUnicodeCodePoints(password) > AuthConstants.PasswordMaxCodePoints)
        {
            errors["password"] = [AuthConstants.Messages.PasswordTooLong];
        }
    }

    private static bool IsValidUsername(string username)
    {
        foreach (char c in username)
        {
            bool allowed =
                (c >= 'A' && c <= 'Z') ||
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c is '_' or '-' or '.';

            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidConventionalAsciiEmail(string email)
    {
        int atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex == email.Length - 1)
        {
            return false;
        }

        // Reject multiple '@' characters
        if (email.IndexOf('@', atIndex + 1) >= 0)
        {
            return false;
        }

        // Enforce printable ASCII only (no spaces, control chars, or non-ASCII)
        foreach (char c in email)
        {
            if (c < 0x21 || c > 0x7E)
            {
                return false;
            }
        }

        ReadOnlySpan<char> local = email.AsSpan(0, atIndex);
        ReadOnlySpan<char> domain = email.AsSpan(atIndex + 1);

        if (local.Length > AuthConstants.EmailLocalPartMaxLength)
        {
            return false;
        }

        if (!IsValidEmailLocalPart(local))
        {
            return false;
        }

        return IsValidEmailDomain(domain);
    }

    private static bool IsValidEmailLocalPart(ReadOnlySpan<char> local)
    {
        if (local[0] == '.' || local[^1] == '.')
        {
            return false;
        }

        bool prevDot = false;
        foreach (char c in local)
        {
            if (c == '.')
            {
                if (prevDot)
                {
                    return false;
                }
                prevDot = true;
                continue;
            }

            prevDot = false;
            bool allowed =
                (c >= 'A' && c <= 'Z') ||
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                "!#$%&'*+/=?^_`{|}~-".Contains(c, StringComparison.Ordinal);

            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidEmailDomain(ReadOnlySpan<char> domain)
    {
        if (domain.Length < 3 || domain[0] == '.' || domain[^1] == '.')
        {
            return false;
        }

        int dotCount = 0;
        int labelStart = 0;

        for (int i = 0; i <= domain.Length; i++)
        {
            if (i == domain.Length || domain[i] == '.')
            {
                ReadOnlySpan<char> label = domain.Slice(labelStart, i - labelStart);
                if (!IsValidDomainLabel(label))
                {
                    return false;
                }

                if (i == domain.Length)
                {
                    // Last label (TLD) must be >= 2 chars and contain at least one ASCII letter
                    if (label.Length < 2 || !ContainsAsciiLetter(label))
                    {
                        return false;
                    }
                }
                else
                {
                    dotCount++;
                }

                labelStart = i + 1;
            }
        }

        return dotCount >= 1;
    }

    private static bool IsValidDomainLabel(ReadOnlySpan<char> label)
    {
        if (label.Length is < 1 or > 63)
        {
            return false;
        }

        if (label[0] == '-' || label[^1] == '-')
        {
            return false;
        }

        foreach (char c in label)
        {
            bool allowed =
                (c >= 'A' && c <= 'Z') ||
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c == '-';

            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAsciiLetter(ReadOnlySpan<char> span)
    {
        foreach (char c in span)
        {
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
            {
                return true;
            }
        }
        return false;
    }
}
