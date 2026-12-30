using Tesserafin.Data.Entities;
using Tesserafin.Server.Core.Cryptography;
using Tesserafin.Server.Implementations.Users;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Users;

public class UserPasswordsTests
{
    private readonly UserPasswords _passwords = new(new CryptographyProvider());

    [Theory]
    [InlineData("right", "right", true)]
    [InlineData("right", "wrong", false)]
    [InlineData("right", "", false)]
    [InlineData("right", null, false)]
    [InlineData("", "", true)]
    [InlineData("", null, true)]
    [InlineData("", "anything", false)]
    public void Matches_OnlyThePasswordOfTheUser(string set, string? entered, bool expected)
    {
        var user = new User("user") { Password = _passwords.Hash(set) };

        Assert.Equal(expected, _passwords.Matches(user, entered));
        Assert.False(_passwords.IsOutdated(user));
    }
}
