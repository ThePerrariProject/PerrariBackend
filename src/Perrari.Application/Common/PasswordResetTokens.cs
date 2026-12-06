using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Perrari.Application.Common;

public static class PasswordResetTokens
{
    public const int TokenBytes = 48;

    public static (string Token, string Hash) Generate()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, Hash(token));
    }

    public static string Hash(string token)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

}