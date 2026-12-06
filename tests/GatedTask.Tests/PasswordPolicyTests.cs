using GatedTask.Core.Services;
using Xunit;

namespace GatedTask.Tests;

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("short!", false)]
    [InlineData("longenough", false)]
    [InlineData("longenough!", true)]
    [InlineData(null, false)]
    public void IsValid_RequiresEightCharactersAndSpecialCharacter(string? password, bool expected)
    {
        Assert.Equal(expected, PasswordPolicy.IsValid(password));
    }
}
