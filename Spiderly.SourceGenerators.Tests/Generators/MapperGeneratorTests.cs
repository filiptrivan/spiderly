using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Tests.Infrastructure;

namespace Spiderly.SourceGenerators.Tests.Generators;

public class MapperGeneratorTests
{
    internal const string M2OSource = """
        using System.Collections.Generic;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Category : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }

                public virtual List<Product> Products { get; } = new();
            }

            [SpiderlyEntity]
            public class Product : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }

                public decimal Price { get; set; }

                [WithMany(nameof(Category.Products))]
                public virtual Category Category { get; set; }
            }
        }

        namespace TestApp.Business.DataMappers
        {
            [SpiderlyDataMapper]
            public partial class Mapper { }
        }
        """;

    // Mapster's convention flattening silently projects a dest prop like "ShippingTierIsBulky"
    // through an OPTIONAL nav (src.ShippingTier.IsBulky) — a LEFT JOIN NULL then crashes the EF
    // shaper on any non-nullable member ("Nullable object must have a value", which
    // took down an admin order grid in production, fixed 2026-07-28). Generated configs must strip the strategy, and the
    // strongly-typed escape hatch for deliberate custom mappings is a Customize* partial hook
    // per config method — real C#, compiler-checked, null-guards expressible.
    [Fact]
    public void GeneratedConfigs_DisableFlattening_AndExposeCustomizePartialHooks()
    {
        var driver = GeneratorTestHarness.Run<MapperGenerator>(M2OSource);
        string mapper = driver.GetRunResult().Results.Single().GeneratedSources
            .Single(s => s.HintName == "Mapper.generated.cs").SourceText.ToString();

        Assert.Contains("ValueAccessingStrategies.Remove(ValueAccessingStrategy.FlattenMember)", mapper);

        foreach (string hook in new[]
        {
            "CustomizeProductDTOToEntityConfig",
            "CustomizeProductToDTOConfig",
            "CustomizeProductProjectToConfig",
            "CustomizeProductExcelProjectToConfig",
        })
        {
            Assert.Contains($"static partial void {hook}(TypeAdapterConfig config);", mapper);
            Assert.Contains($"{hook}(config);", mapper);
        }
    }

    // A pure optional M2O source, with no [WithOne] on any entity. Its snapshot pins the M2O mapper
    // output. The [WithOne] carve-out in IsManyToOneType must not change it. A [Required] M2O emits
    // the same output today.
    [Fact]
    public Task EntityWithM2OAndDataMapper_EmitsMapperConfigs()
    {
        var driver = GeneratorTestHarness.Run<MapperGenerator>(M2OSource);
        return Verify(driver);
    }

    /// <summary>
    /// This generator's pipeline collects entities AND data mappers, so a project holding only the
    /// [SpiderlyDataMapper] partial gets past the `classes.Count == 0` return and then indexes
    /// currentProjectEntities[0] on an empty list — the same shape that made PaginatedResultGenerator
    /// fault on Spiderly.Security, where it surfaces as an opaque, warning-level CS8785.
    /// </summary>
    [Fact]
    public void DataMapperOnlyProject_WithNoEntities_DoesNotFaultTheGenerator()
    {
        const string mapperOnlySource = """
            namespace TestApp.Business.DataMappers
            {
                [SpiderlyDataMapper]
                public partial class Mapper { }
            }
            """;

        Microsoft.CodeAnalysis.GeneratorRunResult result =
            GeneratorTestHarness.Run<MapperGenerator>(mapperOnlySource).GetRunResult().Results.Single();

        Assert.Null(result.Exception);
    }
}
