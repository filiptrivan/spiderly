using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The generated <c>Build</c> in the shapes that <see cref="PaginatedBuildRuntimeBehaviorTests"/> does not
/// run: the keyless M2M junction, and a project that faults the generator. Build's Id DESC fallback and
/// tie-breaker run there (<c>NoClientSort_OrdersByIdDescending</c>, <c>ClientSort_AppliesWithIdDescTieBreaker</c>).
/// A keyless junction gets no Id fallback: <c>ComplexManyToManyListCompilationTests</c> compiles this generator's
/// output for one, and an <c>x.Id</c> sort there fails with CS1061.
/// </summary>
public class PaginatedResultGeneratorTests : IClassFixture<PaginatedResultGeneratorTests.GeneratedBuild>
{
    private readonly GeneratedBuild _generated;

    public PaginatedResultGeneratorTests(GeneratedBuild generated) => _generated = generated;

    private const string Source = """
        using System.Collections.Generic;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Item : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }

                public virtual List<ItemWarehouse> ItemWarehouses { get; } = new();
            }

            [SpiderlyEntity]
            public class Warehouse : BusinessObject<byte>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                public virtual List<ItemWarehouse> ItemWarehouses { get; } = new();
            }

            [M2M]
            [SpiderlyEntity]
            public class ItemWarehouse
            {
                public long ItemId { get; set; }
                [M2MWithMany(nameof(Item.ItemWarehouses))]
                public virtual Item Item { get; set; }

                public byte WarehouseId { get; set; }
                [M2MWithMany(nameof(Warehouse.ItemWarehouses))]
                public virtual Warehouse Warehouse { get; set; }

                public int Stock { get; set; }
            }
        }
        """;

    /// <summary>
    /// Unknown filter/sort fields throw a 400 via <c>PaginationErrors</c> instead of silently no-opping
    /// (behavior spec: <see cref="PaginatedBuildRuntimeBehaviorTests"/>). The text pin covers only the
    /// shape the runtime harness doesn't execute — the M2M junction, which must reject unknown fields
    /// like every other entity even though it has no Id fallback.
    /// </summary>
    [Fact]
    public void Build_EmitsThrowingDefaults_ForTheM2MJunction()
    {
        string build = BuildMethodOf("ItemWarehouse");

        Assert.Contains("throw PaginationErrors.UnknownFilterField(filter.Key,", build);
        Assert.Contains("throw PaginationErrors.UnknownSortField(filterDTO.MultiSortMeta[i].Field,", build);
    }

    /// <summary>
    /// [GenerateCommaSeparatedDisplayName] over a KEYLESS junction is genuinely unsupported: the emitted
    /// filter case is <c>values.Contains(x.Id)</c>, so this generator really does need the child's id type,
    /// and a keyless junction has none. Unlike the collection controls in <c>SpiderlyClassFactory</c>, there
    /// is no branch to move the lookup into — the answer is required.
    /// <para>
    /// The consumer must be told which property is at fault — SPIDERLY029, raised by
    /// <c>CommaSeparatedDisplayNameValidator</c> from <c>EntityValidationGenerator</c> (see
    /// <c>CommaSeparatedDisplayNameDiagnosticTests</c>). THIS test owns the other half: that this generator
    /// merely omits the filter case and keeps emitting. It previously threw the diagnostic itself, which
    /// aborted <c>Execute</c> — the Filtering file was never emitted, so every entity lost <c>Build()</c>
    /// and the consumer got a CS0103 wall instead of the located error.
    /// </para>
    /// </summary>
    [Fact]
    public void CommaSeparatedDisplayName_OverAKeylessJunction_DegradesWithoutKillingTheFile()
    {
        const string source = """
            using System.Collections.Generic;

            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Item : BusinessObject<long>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    [GenerateCommaSeparatedDisplayName]
                    public virtual List<ItemWarehouse> ItemWarehouses { get; } = new();
                }

                [SpiderlyEntity]
                public class Warehouse : BusinessObject<byte>
                {
                    [DisplayName]
                    [Required]
                    public string Name { get; set; }

                    public virtual List<ItemWarehouse> ItemWarehouses { get; } = new();
                }

                [M2M]
                [SpiderlyEntity]
                public class ItemWarehouse
                {
                    public long ItemId { get; set; }
                    [M2MWithMany(nameof(Item.ItemWarehouses))]
                    public virtual Item Item { get; set; }

                    public byte WarehouseId { get; set; }
                    [M2MWithMany(nameof(Warehouse.ItemWarehouses))]
                    public virtual Warehouse Warehouse { get; set; }

                    public int Stock { get; set; }
                }
            }
            """;

        GeneratorRunResult result = GeneratorTestHarness.Run<PaginatedResultGenerator>(source)
            .GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.Empty(result.Diagnostics);

        // One bad property must not delete Build() for every OTHER entity in the project.
        string generated = Assert.Single(result.GeneratedSources).SourceText.ToString();

        Assert.Contains("Build(IQueryable<Item> query", generated);
        Assert.Contains("Build(IQueryable<Warehouse> query", generated);
        // ...but the unfilterable column is simply absent, rather than emitting a broken case.
        Assert.DoesNotContain("itemWarehousesCommaSeparated", generated);
    }

    /// <summary>
    /// A project can hold [SpiderlyDTO] classes without a single [SpiderlyEntity] — Spiderly.Security is
    /// exactly that shape. This generator's pipeline collects entities, DTOs and data mappers, so the
    /// early `classes.Count == 0` return doesn't fire, and it then indexes `currentProjectEntities[0]`
    /// on an empty list. EntitiesToDTOGenerator and ServicesGenerator already guard this; the failure
    /// surfaces as a warning-level CS8785 with the generator silently contributing nothing.
    /// </summary>
    [Fact]
    public void DtoOnlyProject_WithNoEntities_DoesNotFaultTheGenerator()
    {
        const string dtoOnlySource = """
            namespace TestApp.Business.DTO
            {
                [SpiderlyDTO]
                public class SomeDTO
                {
                    public string Name { get; set; }
                }
            }
            """;

        GeneratorRunResult result = GeneratorTestHarness.Run<PaginatedResultGenerator>(dtoOnlySource)
            .GetRunResult().Results.Single();

        Assert.Null(result.Exception);
    }

    /// <summary>
    /// The generator's run over <see cref="Source"/>, made once before the class's first test. The first
    /// Roslyn run of a test process JITs the compiler and reads the metadata references: 2 s of the class's
    /// 3.8 s run alone (measured 2026-12-23). xUnit charged it to whichever test ran first, so the fixture
    /// pays it, and each test's time is then its own work.
    /// </summary>
    public sealed class GeneratedBuild
    {
        public SyntaxTree Tree { get; } =
            GeneratorTestHarness.Run<PaginatedResultGenerator>(Source).GetRunResult().GeneratedTrees
                .Single(t => t.FilePath.EndsWith("PaginatedResultGenerator.generated.cs"));
    }

    /// <summary>
    /// One entity's Build overload, selected structurally by its parameter type so
    /// assertions can't accidentally match another entity's Build.
    /// </summary>
    private string BuildMethodOf(string entityName)
    {
        return _generated.Tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Build"
                && m.ParameterList.Parameters[0].Type?.ToString() == $"IQueryable<{entityName}>")
            .ToString();
    }
}
