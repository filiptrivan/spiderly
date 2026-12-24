using Spiderly.SourceGenerators.Shared;

namespace Spiderly.SourceGenerators.Tests;

public class StringCaseExtensionsTests
{
    #region FirstCharToUpper / FirstCharToLower

    [Theory]
    [InlineData("hello", "Hello")]
    [InlineData("Hello", "Hello")]
    [InlineData("a", "A")]
    public void FirstCharToUpper_NormalInput_ReturnsUppercased(string input, string expected)
    {
        Assert.Equal(expected, input.FirstCharToUpper());
    }

    [Fact]
    public void FirstCharToUpper_Null_ReturnsNull()
    {
        Assert.Null(((string)null!).FirstCharToUpper());
    }

    [Fact]
    public void FirstCharToUpper_Empty_ReturnsNull()
    {
        Assert.Null("".FirstCharToUpper());
    }

    [Theory]
    [InlineData("Hello", "hello")]
    [InlineData("hello", "hello")]
    [InlineData("A", "a")]
    public void FirstCharToLower_NormalInput_ReturnsLowercased(string input, string expected)
    {
        Assert.Equal(expected, input.FirstCharToLower());
    }

    [Fact]
    public void FirstCharToLower_Null_ReturnsNull()
    {
        Assert.Null(((string)null!).FirstCharToLower());
    }

    [Fact]
    public void FirstCharToLower_Empty_ReturnsNull()
    {
        Assert.Null("".FirstCharToLower());
    }

    #endregion

    #region FromPascalToKebabCase

    [Theory]
    [InlineData("UserProfile", "user-profile")]
    [InlineData("User", "user")]
    [InlineData("HTMLParser", "htmlparser")]
    [InlineData("", "")]
    public void FromPascalToKebabCase_VariousInputs_ReturnsKebab(string input, string expected)
    {
        Assert.Equal(expected, input.FromPascalToKebabCase());
    }

    #endregion

    #region SplitCamelCase

    [Theory]
    [InlineData("UserProfile", "User Profile")]
    [InlineData("User", "User")]
    [InlineData("HTMLParser", "HTML Parser")]
    public void SplitCamelCase_VariousInputs_ReturnsSplit(string input, string expected)
    {
        Assert.Equal(expected, input.SplitCamelCase());
    }

    [Fact]
    public void SplitCamelCase_Null_ReturnsNull()
    {
        Assert.Null(((string)null!).SplitCamelCase());
    }

    [Fact]
    public void SplitCamelCase_Empty_ReturnsEmpty()
    {
        Assert.Equal("", "".SplitCamelCase());
    }

    #endregion
}
