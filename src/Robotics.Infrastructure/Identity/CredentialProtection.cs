using System.Security.Cryptography;
using System.Text;

namespace Robotics.Infrastructure.Identity;

internal static class CredentialProtection
{
    private const int Iterations = 210_000;
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] DummyHash = RandomNumberGenerator.GetBytes(64);

    internal static string NormalizeUsername(string? username)
    {
        var normalized = username?.Trim().ToLowerInvariant() ?? "";
        if (normalized.Length is < 3 or > 100 ||
            normalized.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-' or '@')))
            throw new ArgumentException("Invalid username.", nameof(username));
        return normalized;
    }

    internal static (byte[] Salt, byte[] Hash) HashPassword(string password)
    {
        if (password is null || password.Length is < 15 or > 128)
            throw new ArgumentException("Password must contain 15 to 128 characters.", nameof(password));
        var salt = RandomNumberGenerator.GetBytes(32);
        return (salt, Derive(password, salt));
    }

    internal static bool Verify(string? password, byte[]? salt, byte[]? hash)
    {
        if (password is null || password.Length > 128) return false;
        var actual = Derive(password, salt ?? DummySalt);
        try
        {
            return CryptographicOperations.FixedTimeEquals(actual, hash ?? DummyHash) && salt is not null && hash is not null;
        }
        finally { CryptographicOperations.ZeroMemory(actual); }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, 64);

    internal static (string Token, byte[] Hash) NewToken()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        return (token, SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    }

    internal static byte[]? TokenHash(string? token) =>
        token is { Length: 64 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? SHA256.HashData(Encoding.ASCII.GetBytes(token)) : null;
}
