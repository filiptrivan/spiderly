using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The gap this closes: generator unit tests snapshot emitted TEXT and never compile it, so a generator
/// emitting <c>.Value</c> on a non-nullable column, or a member the DTO does not have, is green locally and
/// only fails in CI's e2e job minutes later. See <see cref="GeneratedCodeCompilationHarness"/> for why
/// <see cref="GeneratorTestHarness"/> structurally cannot be widened to catch it.
/// <para>
/// NO ALLOWLIST, by decision. Not a diagnostic-id filter, not a per-generator exclusion. A warning in
/// generated code is the framework's bug, because a consumer cannot edit the file to suppress it and
/// <c>&lt;WarningsAsErrors&gt;Nullable&lt;/WarningsAsErrors&gt;</c> already makes a subset fatal for them. An
/// error in the fixture means the fixture is wrong. Every filter added past this point recreates the
/// situation being fixed, where a green local suite meant nothing.
/// </para>
/// </summary>
public class GeneratedCodeCompilationTests
{
    /// <summary>
    /// An oblivious consumer gets <c>#nullable disable</c> headers and un-annotated DTO properties, so its
    /// generated code differs. This test compiles the fixture graph for it. Two tests below compile the same
    /// graph with <c>NullableContextOptions.Enable</c>, plus one source each, and call <c>AssertCompilesClean</c>:
    /// <see cref="EveryDotNetGenerator_PassesANullableEditorPropertyToItsImageCleanup"/> and
    /// <see cref="EveryDotNetGenerator_IgnoresANullableReadOnlyPropertyOnSave"/>. So no test of its own compiles
    /// the graph with <c>Enable</c>. Those two tests pass <c>Enable</c> explicitly, so a change of the
    /// harness default does not remove that proof.
    /// </summary>
    [Fact]
    public void EveryDotNetGenerator_EmitsCodeThatCompiles_ForAnObliviousConsumer()
    {
        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics, nullable: NullableContextOptions.Disable);

        GeneratedCodeCompilationHarness.AssertCompilesClean(withGenerated, generatorDiagnostics);
    }

    /// <summary>
    /// A <c>[SpiderlyService]</c> class in the namespace of a folder below <c>Services</c>. Why the
    /// registration names it in full: <c>ServicesGenerator.AppendServiceRegistration</c>. The rule needs one
    /// entity, not the fixture graph, so the test brings its own (<c>CompileAllGenerators</c> → <c>entities</c>
    /// says why).
    /// </summary>
    [Fact]
    public void EveryDotNetGenerator_RegistersAServiceOutsideTheServicesNamespace()
    {
        const string ServiceInAFolder = $$"""
            using System.ComponentModel.DataAnnotations;
            using Spiderly.Shared.Attributes;
            using Spiderly.Shared.Attributes.Entity;
            using Spiderly.Shared.BaseEntities;

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
            {
                [SpiderlyEntity]
                public class TaskComment : BusinessObject<long>
                {
                    [DisplayName]
                    [Required]
                    [StringLength(2000, MinimumLength = 1)]
                    public string Content { get; set; } = null!;
                }
            }

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Services.EntityServices
            {
                [SpiderlyService]
                public class TaskCommentService : TaskCommentServiceGenerated
                {
                    public TaskCommentService(EntityServiceDependencies deps) : base(deps) { }
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics, [ServiceInAFolder], NullableContextOptions.Enable, entities: false);

        GeneratedCodeCompilationHarness.AssertCompilesClean(withGenerated, generatorDiagnostics);
    }

    /// <summary>
    /// An optional editor property with stored images. The generated save passes the property to
    /// <c>Helper.ExtractImageUrlsFromHtml</c>, so the helper must take a null value without a warning.
    /// The shape compiles without the entity SSOTs (<c>CompileAllGenerators</c> → <c>entities</c> says why).
    /// </summary>
    [Fact]
    public void EveryDotNetGenerator_PassesANullableEditorPropertyToItsImageCleanup()
    {
        const string OptionalEditorWithImages = $$"""
            using System.ComponentModel.DataAnnotations;
            using Spiderly.Shared.Attributes;
            using Spiderly.Shared.Attributes.Entity;
            using Spiderly.Shared.Attributes.Entity.UI;
            using Spiderly.Shared.BaseEntities;
            using Spiderly.Shared.Enums;

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
            {
                [SpiderlyEntity]
                public class Announcement : BusinessObject<long>
                {
                    [DisplayName]
                    [Required]
                    [StringLength(100, MinimumLength = 1)]
                    public string Title { get; set; } = null!;

                    [UIControlType(nameof(UIControlTypeCodes.Editor))]
                    [S3PublicStorage]
                    [AcceptedFileTypes("image/*")]
                    [StringLength(10000, MinimumLength = 1)]
                    public string? Body { get; set; }
                }
            }

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Services
            {
                [SpiderlyService]
                public class AnnouncementService : AnnouncementServiceGenerated
                {
                    public AnnouncementService(EntityServiceDependencies deps) : base(deps) { }
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics, [OptionalEditorWithImages], NullableContextOptions.Enable, entities: false);

        GeneratedCodeCompilationHarness.AssertCompilesClean(withGenerated, generatorDiagnostics);
    }

    /// <summary>
    /// Server-owned properties of nullable types. The generated DTO-to-entity config ignores a <c>[ReadOnly]</c>
    /// property through Mapster's <c>Func&lt;TDestination, object&gt;</c>, so that function must return a nullable
    /// property without a warning.
    /// </summary>
    [Fact]
    public void EveryDotNetGenerator_IgnoresANullableReadOnlyPropertyOnSave()
    {
        const string NullableServerOwnedValues = $$"""
            using System.ComponentModel.DataAnnotations;
            using Spiderly.Shared.Attributes;
            using Spiderly.Shared.Attributes.Entity;
            using Spiderly.Shared.Attributes.Entity.UI;
            using Spiderly.Shared.BaseEntities;

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
            {
                [SpiderlyEntity]
                public class Gauge : BusinessObject<long>
                {
                    [DisplayName]
                    [Required]
                    [StringLength(100, MinimumLength = 1)]
                    public string Name { get; set; } = null!;

                    [ReadOnly]
                    public decimal? LastReading { get; set; }

                    [ReadOnly]
                    [StringLength(100)]
                    public string? LastReadingNote { get; set; }
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics, [NullableServerOwnedValues], NullableContextOptions.Enable);

        GeneratedCodeCompilationHarness.AssertCompilesClean(withGenerated, generatorDiagnostics);
    }

    /// <summary>
    /// An app implements the framework's interfaces with the nullability their summaries give. The scaffolded
    /// <c>OutboxMessage</c> keeps <c>LastError</c> null until an attempt fails. A resolver returns null for a
    /// recipient that no longer exists. A wrong annotation on the interface warns in the app's own code, which
    /// <c>&lt;WarningsAsErrors&gt;Nullable&lt;/WarningsAsErrors&gt;</c> makes fatal.
    /// </summary>
    [Fact]
    public void AnAppImplementsTheFrameworkInterfacesWithTheirDocumentedNullability()
    {
        const string ResolverOfARemovedRecipient = $$"""
            using Spiderly.Shared.Interfaces;

            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Services
            {
                public class RecipientResolver : INotificationRecipientResolver
                {
                    public Task<INotificationRecipient?> ResolveAsync(long recipientId) =>
                        Task.FromResult<INotificationRecipient?>(null);
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(out _, [ResolverOfARemovedRecipient]);

        HashSet<SyntaxTree> implementations = new[] { "Business.Entities.OutboxMessage", "Business.Services.RecipientResolver" }
            .Select(name => withGenerated.GetTypeByMetadataName($"{GeneratedCodeCompilationHarness.AppName}.{name}"))
            .Select(type => Assert.Single(Assert.IsAssignableFrom<INamedTypeSymbol>(type).Locations).SourceTree)
            .OfType<SyntaxTree>()
            .ToHashSet();

        string[] warnings = withGenerated.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Warning)
            .Where(d => d.Location.SourceTree is not null && implementations.Contains(d.Location.SourceTree))
            .Select(GeneratedCodeCompilationHarness.Describe)
            .Distinct()
            .ToArray();

        Assert.Equal(2, implementations.Count);
        Assert.True(warnings.Length == 0, $"The app's code raised {warnings.Length} warning(s):\n{string.Join("\n", warnings)}");
    }

    [Fact]
    public void NegativeControl_ABrokenEntityIsReported()
    {
        // Proves the harness is not a placebo. A detector whose only evidence is "it went red once, on an
        // unrelated pre-existing bug" is weakly validated; this validates it on every run. The entity below
        // references a type that does not exist, so the compilation MUST fail — if this test ever goes green,
        // the harness has stopped compiling anything and the test above is meaningless.
        const string BrokenEntity = $$"""
            namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
            {
                [SpiderlyEntity]
                public class Deliberately : Spiderly.Shared.BaseEntities.BusinessObject<long>
                {
                    [System.ComponentModel.DataAnnotations.Required]
                    public ThisTypeDoesNotExist Broken { get; set; } = null!;
                }
            }
            """;

        Compilation withGenerated = GeneratedCodeCompilationHarness.CompileAllGenerators(out _, [BrokenEntity]);

        Assert.Contains(
            withGenerated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error),
            d => d.Id == "CS0246");
    }
}
