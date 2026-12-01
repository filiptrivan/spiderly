using System.Text.Json;
using Spiderly.Shared.Extensions;

namespace Spiderly.Shared.Tests;

public class FirstCharToLowerTests
{
    [Theory]
    [InlineData("Name", "name")]
    [InlineData("A", "a")]
    [InlineData("EMAIL", "email")]
    [InlineData("HTMLParser", "htmlParser")]
    [InlineData("eMAIL", "eMAIL")]
    public void FirstCharToLower_RuntimeCopy_LowersLeadingUpperCaseRun(string input, string expected)
    {
        Assert.Equal(expected, input.FirstCharToLower());
    }

    // The generated frontend must match the names the backend's JSON contract produces, so the runtime copy
    // must agree with System.Text.Json's CamelCase policy (what ASP.NET Core applies by default).
    [Theory]
    [InlineData("Name")]
    [InlineData("EMAIL")]
    [InlineData("HTMLParser")]
    [InlineData("ID")]
    [InlineData("UserId")]
    [InlineData("A")]
    public void FirstCharToLower_RuntimeCopy_MatchesJsonCamelCasePolicy(string input)
    {
        Assert.Equal(JsonNamingPolicy.CamelCase.ConvertName(input), input.FirstCharToLower());
    }
}
