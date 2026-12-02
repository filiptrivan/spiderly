using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Collections.Immutable;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The junction shapes of a <c>[ComplexManyToManyList]</c>, each compiled with every .NET generator. A complex
/// many-to-many list is the one collection control whose generated update reads the junction's payload columns,
/// so each shape here is one way that read can fail to compile. <see cref="GeneratedCodeCompilationTests"/> says
/// why no warning in generated code is allowed.
/// </summary>
public class ComplexManyToManyListCompilationTests
{
    /// <summary>
    /// A <c>[ComplexManyToManyList]</c> over a KEYLESS <c>[M2M]</c> junction — the one collection control
    /// whose extracted entity IS the junction, so it is the shape that asks a keyless class for an id type.
    /// The entity SSOT could not catch this on its own: its only junction, <c>ProjectMember</c>, is
    /// <c>[M2M]</c> but <b>keyed</b> (<c>BusinessObject&lt;long&gt;</c>), payload-free, and reached by a
    /// MultiAutocomplete — so the keyless axis was structurally absent, and a release shipped that faulted
    /// six generators and left a consumer with ~1200 CS0246s.
    /// <para>
    /// Lives here rather than as a per-generator theory so it covers all ten generators with no
    /// hand-maintained list, and compiles the output instead of only asserting the absence of a fault. That
    /// is what caught the SECOND defect in this shape — the junction's own M2M service emitted
    /// <c>dto.FkId.Value</c> on a always-nullable DTO column, CS8629 under NRT-on.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(NullableContextOptions.Disable)]
    [InlineData(NullableContextOptions.Enable)]
    public void EveryDotNetGenerator_HandlesAComplexManyToManyListOverAKeylessJunction(NullableContextOptions nullable)
    {
        const string KeylessJunctionWithPayload = $$"""
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            using Spiderly.Shared.Attributes.Entity;
            using Spiderly.Shared.Attributes.Entity.UI;
            using Spiderly.Shared.BaseEntities;

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
            {
                [SpiderlyEntity]
                public class Depot : BusinessObject<long>
                {
                    [DisplayName]
                    [Required]
                    public string Name { get; set; } = null!;

                    [ComplexManyToManyList]
                    public virtual List<DepotArticle> DepotArticles { get; } = new();
                }

                [SpiderlyEntity]
                public class Article : BusinessObject<byte>
                {
                    [DisplayName]
                    [Required]
                    public string Name { get; set; } = null!;

                    public virtual List<DepotArticle> DepotArticles { get; } = new();
                }

                [M2M]
                [SpiderlyEntity]
                public class DepotArticle
                {
                    public long DepotId { get; set; }
                    [M2MWithMany(nameof(Depot.DepotArticles))]
                    public virtual Depot Depot { get; set; } = null!;

                    public byte ArticleId { get; set; }
                    [M2MWithMany(nameof(Article.DepotArticles))]
                    public virtual Article Article { get; set; } = null!;

                    public int Stock { get; set; }
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics, [KeylessJunctionWithPayload], nullable);

        GeneratedCodeCompilationHarness.AssertCompilesClean(withGenerated, generatorDiagnostics);
    }
}
