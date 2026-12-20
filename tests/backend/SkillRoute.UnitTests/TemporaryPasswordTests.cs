using SkillRoute.Api.Modules.IdentityAndOrganizations;

namespace SkillRoute.UnitTests;

public sealed class TemporaryPasswordTests
{
    [Fact]
    public void GeneratedPasswordsMeetEveryIdentityRequirement()
    {
        var passwords = Enumerable.Range(0, 64).Select(_ => TemporaryPasswords.Create()).ToArray();

        Assert.All(passwords, password =>
        {
            Assert.Equal(24, password.Length);
            Assert.Contains(password, char.IsAsciiLetterUpper);
            Assert.Contains(password, char.IsAsciiLetterLower);
            Assert.Contains(password, char.IsAsciiDigit);
            Assert.Contains(password, character => !char.IsAsciiLetterOrDigit(character));
        });
        Assert.Equal(passwords.Length, passwords.Distinct(StringComparer.Ordinal).Count());
    }
}
