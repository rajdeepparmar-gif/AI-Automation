using System.Security.Cryptography;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using MyCompany.Application.Abstractions;

namespace MyCompany.Infrastructure.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing with full Unicode preservation and constant-time verification.
/// </summary>
public sealed class PasswordHasherService : IPasswordHasherService
{
    private const string FormatPrefix = "v1";
    private const int DefaultIterations = 310_000;
    private const int SaltSizeBytes = 16;
    private const int SubkeySizeBytes = 32;

    private readonly string _dummyHash;

    public PasswordHasherService()
    {
        _dummyHash = HashPassword("TimingResistanceDummyPassword!#2026");
    }

    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] subkey = KeyDerivation.Pbkdf2(
            password: password,
            salt: salt,
            prf: KeyDerivationPrf.HMACSHA256,
            iterationCount: DefaultIterations,
            numBytesRequested: SubkeySizeBytes);

        return $"{FormatPrefix}${DefaultIterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(subkey)}";
    }

    public bool VerifyPassword(string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrEmpty(hashedPassword) || string.IsNullOrEmpty(providedPassword))
        {
            return false;
        }

        string[] parts = hashedPassword.Split('$');
        if (parts.Length != 4 || parts[0] != FormatPrefix)
        {
            return false;
        }

        if (!int.TryParse(parts[1], out int iterations) || iterations < 1)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expectedSubkey = Convert.FromBase64String(parts[3]);

            byte[] actualSubkey = KeyDerivation.Pbkdf2(
                password: providedPassword,
                salt: salt,
                prf: KeyDerivationPrf.HMACSHA256,
                iterationCount: iterations,
                numBytesRequested: expectedSubkey.Length);

            return CryptographicOperations.FixedTimeEquals(actualSubkey, expectedSubkey);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public void VerifyDummyPassword(string providedPassword)
    {
        _ = VerifyPassword(_dummyHash, string.IsNullOrEmpty(providedPassword) ? "x" : providedPassword);
    }
}
