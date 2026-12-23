using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Linq;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The generated holders check (<c>MediaAddressHoldersGenerated</c>) asks every blob column of the app, so a new blob column
/// joins it with no code by hand. It asks no editor column, whose value is HTML.
/// </summary>
public class MediaAddressHoldersGeneratorTests
{
    private const string Source = """
        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Gadget : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                [S3PublicStorage]
                [AcceptedFileTypes("image/*")]
                [StringLength(1000)]
                public string PhotoUrl { get; set; }

                [UIControlType(nameof(UIControlTypeCodes.Editor))]
                [S3PublicStorage]
                [AcceptedFileTypes("image/*")]
                public string Body { get; set; }
            }

            [SpiderlyEntity]
            public class Manual : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                [S3PrivateStorage]
                [AcceptedFileTypes("application/pdf")]
                [StringLength(1000)]
                public string DocumentKey { get; set; }
            }

            [SpiderlyEntity]
            public class Note : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                // A new column goes here.
            }
        }
        """;

    [Fact]
    public void EveryBlobColumn_IsPartOfTheGeneratedHoldersCheck_AndNoEditorColumnIs()
    {
        string holders = GeneratedHolders(Source);

        Assert.Contains("DbSet<global::TestApp.Business.Entities.Gadget>().AnyAsync(x => x.PhotoUrl == address", holders);
        Assert.Contains("DbSet<global::TestApp.Business.Entities.Manual>().AnyAsync(x => x.DocumentKey == address", holders);
        Assert.DoesNotContain("x.Body", holders);
        Assert.DoesNotContain("Note", holders);
    }

    [Fact]
    public void ANewBlobColumn_JoinsTheGeneratedHoldersCheck()
    {
        string withNewColumn = Source.Replace(
            "// A new column goes here.",
            "[DiskStorage] [AcceptedFileTypes(\"application/pdf\")] [StringLength(1000)] public string AttachmentKey { get; set; }");
        Assert.NotEqual(Source, withNewColumn);

        string holders = GeneratedHolders(withNewColumn);

        Assert.Contains("DbSet<global::TestApp.Business.Entities.Note>().AnyAsync(x => x.AttachmentKey == address", holders);
    }

    private static string GeneratedHolders(string source)
    {
        var result = GeneratorTestHarness.Run<ServicesGenerator>(source).GetRunResult();
        var holders = result.GeneratedTrees.SingleOrDefault(tree => tree.FilePath.EndsWith("MediaAddressHoldersGenerated.generated.cs"));
        Assert.True(holders != null, string.Join("\n", result.Diagnostics));
        return holders!.ToString();
    }
}
