using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Shared;
using System.Reflection;

namespace Spiderly.SourceGenerators.Tests;

/// <summary>
/// The SPIDERLY### IDs are one sequence spread over several classes, so a new descriptor in one
/// class can reuse an ID that another class holds. A reused ID makes a consumer's suppression
/// turn off two unrelated checks.
/// </summary>
public class DiagnosticIdTests
{
    [Fact]
    public void EachDiagnosticDescriptor_HasItsOwnId()
    {
        string[] ids = typeof(SpiderlyDiagnostics).Assembly.GetTypes()
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(DiagnosticDescriptor))
            .Select(field => ((DiagnosticDescriptor)field.GetValue(null)!).Id)
            .ToArray();

        Assert.NotEmpty(ids);
        Assert.Empty(ids.GroupBy(id => id).Where(group => group.Count() > 1).Select(group => group.Key));
    }
}
