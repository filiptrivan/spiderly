using System.Linq.Expressions;
using Mapster;
using Mapster.Models;

namespace Spiderly.SourceGenerators.Tests.Generators;

// Mapster's default rules are process-wide. The generated Mapper strips FlattenMember from them when it runs and
// never restores it, so every test class that runs generated mappers shares this collection. xUnit builds the
// fixture before the first test of the collection runs, so MapsterDefaultRules sees the untouched defaults.
[CollectionDefinition(Name)]
public class MapsterGlobalRulesCollection : ICollectionFixture<MapsterDefaultRules>
{
    public const string Name = "MapsterGlobalRules";
}

public sealed class MapsterDefaultRules
{
    public IReadOnlyList<IReadOnlyList<Func<Expression, IMemberModel, CompileArgument, Expression>>> Strategies { get; }

    public MapsterDefaultRules()
    {
        Strategies = new TypeAdapterConfig().Rules
            .Select(rule => (IReadOnlyList<Func<Expression, IMemberModel, CompileArgument, Expression>>)rule.Settings.ValueAccessingStrategies.ToList())
            .ToList();
    }
}
