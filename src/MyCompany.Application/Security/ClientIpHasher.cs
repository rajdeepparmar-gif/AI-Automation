using System.Security.Cryptography;
using System.Text;

namespace MyCompany.Application.Security;

public static class ClientIpHasher
{
    public static string? HashIp(string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(clientIp))
        {
            return null;
        }

        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(clientIp.Trim()));
        return Convert.ToHexStringLower(bytes);
    }
}
