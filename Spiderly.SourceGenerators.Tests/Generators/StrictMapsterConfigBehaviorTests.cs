using System.Reflection;
using Mapster;

namespace Spiderly.SourceGenerators.Tests.Generators;

// Behavioral pin for the Mapster semantics the generated Mapper relies on
// (MapperGeneratorTests pins only the emitted STRINGS). Two contracts:
//
// 1. NewStrictConfig (replicated verbatim from MapperGenerator's emitted helper): removing
//    ValueAccessingStrategy.FlattenMember stops convention flattening (dest.NavX no longer
//    silently resolves through src.Nav.X — the crash class MapperGeneratorTests describes) while
//    exact-name convention and explicit .Map keep working.
// 2. Precedence the Customize* hook docs promise: .Map is first-registration-wins (a hook
//    .Map on an already-mapped member is a no-op) and .Ignore beats an earlier .Map.
//
// If a Mapster upgrade changes any of these, this file fails instead of the docs silently lying.
//
// Every new TypeAdapterConfig shares its template rules, and so their strategy lists, with
// TypeAdapterConfig.RulesTemplate (measured on Mapster 7.4.0). So NewStrictConfig strips
// flattening from each config the process makes after it, and it never puts it back. The
// generated Mappers do the same strip: the runtime tests (SaveStepsRuntimeTests,
// UniqueViolationRuntimeTests) run them in this process, in parallel with this class. CI runs
// 46539317622 and 46557005828 ran the default-config test after such a strip, and it failed.
// So the default-config test builds its config from a new copy of Mapster's own rule template,
// which no strip has touched.
public class StrictMapsterConfigBehaviorTests
{
    private class Nav
    {
        public bool IsBulky { get; set; }
        public string Name { get; set; } = "";
    }

    private class Src
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";

        // Optional by design — the flattening hazard this file pins is exactly a null nav.
        public Nav? Nav { get; set; }
    }

    private class Dst
    {
        public long Id { get; set; }

        // Both are legitimately null on a mapped instance: Title when a config .Ignore()s it,
        // NavName when the source nav is null (see the assertions below).
        public string? Title { get; set; }
        public bool? NavIsBulky { get; set; }
        public string? NavName { get; set; }
    }

    // Verbatim body of the helper MapperGenerator emits into every generated Mapper class.
    private static TypeAdapterConfig NewStrictConfig()
    {
        TypeAdapterConfig config = new();

        foreach (TypeAdapterRule rule in config.Rules)
            rule.Settings.ValueAccessingStrategies.Remove(ValueAccessingStrategy.FlattenMember);

        return config;
    }

    // A config whose template rules are Mapster's own defaults, built new by Mapster's private
    // CreateRuleTemplate, so a strip on the shared RulesTemplate does not reach it.
    private static TypeAdapterConfig NewConfigFromPristineTemplate()
    {
        MethodInfo createRuleTemplate = typeof(TypeAdapterConfig).GetMethod(
            "CreateRuleTemplate", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException(
                "Mapster no longer has TypeAdapterConfig.CreateRuleTemplate: find its new rule template.");
        var pristineRules = (List<TypeAdapterRule>)createRuleTemplate.Invoke(null, null)!;

        TypeAdapterConfig config = new();
        config.Rules.RemoveAll(rule => TypeAdapterConfig.RulesTemplate.Contains(rule));
        config.Rules.InsertRange(0, pristineRules);
        return config;
    }

    [Fact]
    public void StrictConfig_DoesNotFlatten_ButKeepsExactNameAndExplicitMaps()
    {
        TypeAdapterConfig config = NewStrictConfig();
        config.NewConfig<Src, Dst>()
            .Map(dest => dest.NavName, src => src.Nav != null ? src.Nav.Name : null);

        Dst dst = new Src { Id = 5, Title = "probe", Nav = new Nav { IsBulky = true, Name = "alati" } }
            .Adapt<Dst>(config);

        Assert.Null(dst.NavIsBulky); // would be true if FlattenMember still resolved Nav.IsBulky
        Assert.Equal("probe", dst.Title);
        Assert.Equal("alati", dst.NavName);
    }

    [Fact]
    public void DefaultConfig_StillFlattens_SoStrippingStaysNecessary()
    {
        TypeAdapterConfig config = NewConfigFromPristineTemplate();
        config.NewConfig<Src, Dst>();

        Dst dst = new Src { Nav = new Nav { IsBulky = true } }.Adapt<Dst>(config);

        Assert.True(dst.NavIsBulky); // if Mapster ever flips the default, the strip becomes dead weight — revisit
    }

    [Fact]
    public void MapIsFirstRegistrationWins_AndIgnoreBeatsEarlierMap()
    {
        TypeAdapterConfig config = NewStrictConfig();
        config.NewConfig<Src, Dst>()
            .Map(dest => dest.NavName, src => "generated")
            .Map(dest => dest.Title, src => "generated");

        // The Customize* hook pattern: ForType after NewConfig on the same pair.
        config.ForType<Src, Dst>()
            .Map(dest => dest.NavName, src => "hook") // must be a no-op
            .Ignore(dest => dest.Title!);             // must win ('!' only to box a nullable into Mapster's Func<T, object>)

        Dst dst = new Src().Adapt<Dst>(config);

        Assert.Equal("generated", dst.NavName);
        Assert.Null(dst.Title);
    }
}
