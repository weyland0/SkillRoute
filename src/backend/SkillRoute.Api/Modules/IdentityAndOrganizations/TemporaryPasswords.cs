using System.Security.Cryptography;

namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal static class TemporaryPasswords
{
    internal static string Create()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@$%&*";
        const string alphabet = upper + lower + digits + symbols;

        Span<char> password = stackalloc char[24];
        password[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        password[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        password[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        password[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        RandomNumberGenerator.GetItems(alphabet.AsSpan(), password[4..]);
        RandomNumberGenerator.Shuffle(password);
        return new string(password);
    }
}
