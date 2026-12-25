using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Spiderly.SourceGenerators.Angular;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// An entity property of an enum that a referenced assembly declares (for example Spiderly.Shared's
/// <c>UploadStatusCodes</c>, which <c>IUploadRecord.Status</c> requires). The syntax path sees only the enums of
/// the current compilation, so such a property read as a many-to-one navigation and gave SPIDERLY015.
/// </summary>
public sealed class ReferencedSpiderlyEnumTests : IDisposable
{
    // Compiles to its own assembly. It references Spiderly.Shared, as an app's library would, so it can carry
    // the real [SpiderlyEnum] attribute.
    private const string ReferencedEnums = """
        namespace Fixture.Shipping
        {
            [Spiderly.Shared.Attributes.SpiderlyEnum]
            public enum ShipmentStatusCodes
            {
                Packed = 1,
                Sent = 2,
            }

            public enum CarrierCodes
            {
                Road = 1,
            }
        }
        """;

    private static string EntityWithPropertyOf(string enumName) => $$"""
        using Fixture.Shipping;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Shipment : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Code { get; set; }

                [Required]
                public {{enumName}} Status { get; set; }
            }
        }
        """;

    private static IReadOnlyList<MetadataReference> ReferencesWithEnums()
    {
        CSharpCompilation referenced = CSharpCompilation.Create(
            assemblyName: "Fixture.Shipping",
            syntaxTrees: [CSharpSyntaxTree.ParseText(ReferencedEnums)],
            references: TestMetadataReferences.All,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return TestMetadataReferences.All.Append(referenced.ToMetadataReference()).ToList();
    }

    [Fact]
    public void GetSpiderlyEnumsFromCompilation_ReadsTheSpiderlyEnumsOfAReferencedAssembly()
    {
        Compilation compilation = CSharpCompilation.Create(
            assemblyName: "TestApp.Business",
            references: ReferencesWithEnums());

        ImmutableArray<ReferencedSpiderlyEnum> enums = ReferencedAssemblyAnalyzer.GetSpiderlyEnumsFromCompilation(compilation);

        ReferencedSpiderlyEnum shipment = Assert.Single(enums, e => e.Name == "ShipmentStatusCodes");
        Assert.Equal("Fixture.Shipping", shipment.Namespace);
        Assert.Equal(["Packed=1", "Sent=2"], shipment.Items.Select(i => $"{i.Name}={i.Value}"));
        Assert.DoesNotContain(enums, e => e.Name == "CarrierCodes");
        Assert.Contains(enums, e => e.Name == "UploadStatusCodes" && e.Namespace == "Spiderly.Shared.Media");
    }

    /// <summary>Generated code names an enum by its short name, so a name two referenced enums share stays out.</summary>
    [Fact]
    public void GetSpiderlyEnumsFromCompilation_LeavesOutANameThatTwoReferencedEnumsShare()
    {
        CSharpCompilation other = CSharpCompilation.Create(
            assemblyName: "Fixture.Warehouse",
            syntaxTrees: [CSharpSyntaxTree.ParseText("""
                namespace Fixture.Warehouse
                {
                    [Spiderly.Shared.Attributes.SpiderlyEnum]
                    public enum ShipmentStatusCodes { Stored = 1 }
                }
                """)],
            references: TestMetadataReferences.All,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Compilation compilation = CSharpCompilation.Create(
            assemblyName: "TestApp.Business",
            references: ReferencesWithEnums().Append(other.ToMetadataReference()));

        Assert.DoesNotContain(ReferencedAssemblyAnalyzer.GetSpiderlyEnumsFromCompilation(compilation), e => e.Name == "ShipmentStatusCodes");
    }

    /// <summary>
    /// The DTO is the shape <c>IsEnum</c> decides: an enum property stays one scalar property, and a navigation
    /// gets <c>StatusId</c> and <c>StatusDisplayName</c>. The alias lets the DTO name the enum by its short name.
    /// </summary>
    [Fact]
    public void APropertyOfAReferencedSpiderlyEnum_IsAnEnum_AndGivesNoMissingWithMany()
    {
        GeneratorDriverRunResult result = GeneratorTestHarness
            .Run<EntitiesToDTOGenerator>(EntityWithPropertyOf("ShipmentStatusCodes"), references: ReferencesWithEnums())
            .GetRunResult();

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "SPIDERLY015");
        string dto = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("using ShipmentStatusCodes = Fixture.Shipping.ShipmentStatusCodes;", dto);
        Assert.Matches(@"public ShipmentStatusCodes\?? Status \{", dto);
        Assert.DoesNotContain("StatusDisplayName", dto);
        Assert.DoesNotContain("StatusId", dto);
        Assert.DoesNotContain("UploadStatusCodes", dto); // a referenced enum that no entity uses gets no alias
    }

    /// <summary>The app's own enum of the same name wins: an alias would make the DTO's type differ from the entity's.</summary>
    [Fact]
    public void AnAppEnumOfTheSameName_GetsNoAliasToTheReferencedEnum()
    {
        string source = EntityWithPropertyOf("ShipmentStatusCodes").Replace("using Fixture.Shipping;", "") + """

            namespace TestApp.Business.Enums
            {
                [SpiderlyEnum]
                public enum ShipmentStatusCodes
                {
                    Packed = 1,
                }
            }
            """;

        GeneratorDriverRunResult result = GeneratorTestHarness
            .Run<EntitiesToDTOGenerator>(source, references: ReferencesWithEnums())
            .GetRunResult();

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "SPIDERLY015");
        Assert.DoesNotContain("Fixture.Shipping", Assert.Single(result.GeneratedTrees).ToString());
    }

    [Fact]
    public void APropertyOfAReferencedEnumWithoutSpiderlyEnum_StillReadsAsANavigation()
    {
        GeneratorDriverRunResult result = GeneratorTestHarness
            .Run<EntitiesToDTOGenerator>(EntityWithPropertyOf("CarrierCodes"), references: ReferencesWithEnums())
            .GetRunResult();

        Assert.Contains(result.Diagnostics, d => d.Id == "SPIDERLY015" && d.GetMessage().Contains("'Shipment.Status'"));
    }

    private readonly string _appFolder = Path.Combine(Path.GetTempPath(), $"spiderly-referenced-enum-{Guid.NewGuid():N}");

    private string ProjectDir => Path.Combine(_appFolder, "Backend", "TestApp.Business");

    private string BusinessFolder => Path.Combine(_appFolder, "Frontend", "src", "app", "business");

    public ReferencedSpiderlyEnumTests()
    {
        // A generator writes into its folder but never creates it; `spiderly init` does.
        foreach (string folder in new[] { "entities", "enums" })
            Directory.CreateDirectory(Path.Combine(BusinessFolder, folder));
    }

    public void Dispose() => Directory.Delete(_appFolder, recursive: true);

    /// <summary>
    /// The Upload record of the init template: the generated entity imports <c>UploadStatusCodes</c> from the
    /// generated enums, so that file must declare it, though the enum lives in Spiderly.Shared.
    /// </summary>
    [Fact]
    public void TheUploadRecordEntity_NamesAnUploadStatusCodesThatTheGeneratedEnumsDeclare()
    {
        const string UploadRecord = """
            using Spiderly.Shared.Media;

            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class UploadRecord : BusinessObject<long>
                {
                    [Required]
                    [StringLength(1000, MinimumLength = 1)]
                    public string Address { get; set; }

                    [Required]
                    public UploadStatusCodes Status { get; set; }
                }
            }
            """;

        string entities = Generate<NgEntitiesGenerator>(UploadRecord, Path.Combine("entities", "entities.generated.ts"));
        string enums = Generate<NgEnumsGenerator>(UploadRecord, Path.Combine("enums", "enums.generated.ts"));

        Assert.Contains("import { UploadStatusCodes } from \"../enums/enums.generated\";", entities);
        Assert.Contains("status?: UploadStatusCodes;", entities);
        Assert.Contains("export enum UploadStatusCodes\n{\n    Pending = 1,\n\tUsed = 2,\n}", enums);
        Assert.Contains("export function getUploadStatusCodesNamebookList(", enums);
    }

    /// <summary>A referenced enum that no entity uses stays out of the app's enums file.</summary>
    [Fact]
    public void AnUnusedReferencedSpiderlyEnum_IsNotEmittedToTheGeneratedEnums()
    {
        const string NoEnumProperty = """
            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Memo : BusinessObject<long>
                {
                    [DisplayName]
                    public string Content { get; set; }
                }
            }
            """;

        string enums = Generate<NgEnumsGenerator>(NoEnumProperty, Path.Combine("enums", "enums.generated.ts"));

        Assert.DoesNotContain("UploadStatusCodes", enums);
    }

    private string Generate<TGenerator>(string source, string file)
        where TGenerator : IIncrementalGenerator, new()
    {
        GeneratorDriverRunResult result = GeneratorTestHarness.Run<TGenerator>(source, projectDir: ProjectDir).GetRunResult();
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        string path = Path.Combine(BusinessFolder, file);
        Assert.True(File.Exists(path), $"{typeof(TGenerator).Name} wrote no {file}.");

        return File.ReadAllText(path).Replace("\r\n", "\n");
    }
}
