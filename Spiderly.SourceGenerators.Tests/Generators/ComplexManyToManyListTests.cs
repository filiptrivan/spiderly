using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Pins the ComplexManyToManyList service template. The generated Get/GetDefault methods
/// deliberately emit placeholder junction DTOs (null FKs, null additional columns) for every
/// other-side entity without a record, and the generated form posts them back verbatim — so the
/// generated Update method must treat all-null rows as "no record" and must never read the
/// current-side FK from the DTO (the id parameter is the truth). Regression: saving a product-like entity
/// 500'd with "Nullable object must have a value" on dto.ProductVariantId.Value for exactly
/// such a placeholder row.
/// </summary>
public class ComplexManyToManyListTests
{
    /// <summary>
    /// A [ComplexManyToManyList] over a KEYLESS [M2M] junction carrying one payload column — the shape
    /// a consuming app ships as ProductVariant -> ProductVariantWarehouse(Stock).
    /// </summary>
    private const string KeylessJunctionWithPayloadSource = """
        using System.Collections.Generic;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Item : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }

                [ComplexManyToManyList]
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

    [Fact]
    public Task JunctionWithSingleAdditionalField_UpdateSkipsPlaceholderRowsAndIgnoresDtoParentFk()
    {
        var driver = GeneratorTestHarness.Run<ServicesGenerator>(KeylessJunctionWithPayloadSource);
        return Verify(driver);
    }

    /// <summary>
    /// The junction has no primary key, and the DTO-shape factory must not ask it for one. Building
    /// <c>ItemSaveBodyDTO</c>/<c>ItemMainUIFormDTO</c> walks Item's collection-control properties, and for
    /// the [ComplexManyToManyList] branch the control carries the junction's own DTOs — an id type is
    /// never emitted. Computing it eagerly anyway (before the branch that needs it) made the throwing
    /// <c>GetIdType</c> kill the whole DTO-building path: six generators died with SPIDERLY024 and the
    /// consumer saw ~1200 CS0246s for DTOs that were never emitted.
    /// <para>
    /// <see cref="JunctionWithSingleAdditionalField_UpdateSkipsPlaceholderRowsAndIgnoresDtoParentFk"/>
    /// covers the same shape but runs only ServicesGenerator, which reaches the class factory by a path
    /// that never builds the SaveBody/MainUIForm shapes — which is why it stayed green through this.
    /// </para>
    /// <para>
    /// NOT covered here: <c>NgEntitiesGenerator</c>, which faulted on the same root cause in a real build.
    /// It builds its pipeline with <c>CreatePipelineWithCallingPath</c> and writes to a real
    /// <c>Frontend/src/...</c> file, so the in-memory harness gives it no calling path and it dies with
    /// <c>ArgumentNullException (path)</c> for ANY entity shape — structurally unreachable from here, same
    /// as <c>ControllerGenerator</c>. The fix it needs is the shared one in <c>SpiderlyClassFactory</c>.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(typeof(EntitiesToDTOGenerator))]
    [InlineData(typeof(ExcelPropertiesGenerator))]
    [InlineData(typeof(FluentValidationGenerator))]
    [InlineData(typeof(MapperGenerator))]
    [InlineData(typeof(PaginatedResultGenerator))]
    public void ComplexManyToManyListOverAKeylessJunction_DoesNotFaultTheDTOBuildingGenerators(Type generatorType)
    {
        GeneratorRunResult result = GeneratorTestHarness.Run(generatorType, KeylessJunctionWithPayloadSource)
            .GetRunResult().Results.Single();

        // A fault inside the source-output stage becomes SPIDERLY024 with a null Exception
        // (RegisterSafeImplementationSourceOutput); one inside a pipeline Select stage still lands in
        // Exception. Both are worth asserting.
        Assert.Null(result.Exception);
        Assert.DoesNotContain(result.Diagnostics, x => x.Id == SafeSourceOutput.GeneratorFaulted.Id);
        // "No fault" would also hold for a generator that silently emitted nothing.
        Assert.NotEmpty(result.GeneratedSources);
    }

    [Fact]
    public void ComplexManyToManyListOverAKeylessJunction_EmitsJunctionDTOsAndNoIdList()
    {
        GeneratedSourceResult generated = GeneratorTestHarness.Run<EntitiesToDTOGenerator>(KeylessJunctionWithPayloadSource)
            .GetRunResult().Results.Single()
            .GeneratedSources.Single(x => x.HintName == "DTOList.generated.cs");

        string dtos = generated.SourceText.ToString();

        Assert.Contains("class ItemWarehouseDTO", dtos);
        Assert.Contains("class ItemSaveBodyDTO", dtos);
        // The control that faulted carries the junction's DTOs...
        Assert.Contains("List<ItemWarehouseDTO> ItemWarehouses", dtos);
        // ...and never an id list, which is why asking the junction for an id type was the bug.
        Assert.DoesNotContain("SelectedItemWarehousesIds", dtos);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[ReadOnly] public int PlayCount { get; set; }")]
    [InlineData("[SystemColumn] public int? SyncTick { get; set; }")]
    public void JunctionWithoutAWritableDataColumn_ReportsSPIDERLY023(string dataColumn)
    {
        // The update method couldn't tell a linked row from a placeholder (both carry only FKs, and the body
        // does not decide a server-owned column), so the generator must refuse the shape instead of emitting
        // link-everything semantics — simple many-to-many is the correct attribute there.
        string source = $$"""
            using System.Collections.Generic;

            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Playlist : BusinessObject<long>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    [ComplexManyToManyList]
                    public virtual List<PlaylistSong> PlaylistSongs { get; } = new();
                }

                [SpiderlyEntity]
                public class Song : BusinessObject<long>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    public virtual List<PlaylistSong> PlaylistSongs { get; } = new();
                }

                [M2M]
                [SpiderlyEntity]
                public class PlaylistSong
                {
                    public long PlaylistId { get; set; }
                    [M2MWithMany(nameof(Playlist.PlaylistSongs))]
                    public virtual Playlist Playlist { get; set; }

                    public long SongId { get; set; }
                    [M2MWithMany(nameof(Song.PlaylistSongs))]
                    public virtual Song Song { get; set; }

                    {{dataColumn}}
                }
            }
            """;

        var driver = GeneratorTestHarness.Run<ServicesGenerator>(source);

        var diagnostic = driver.GetRunResult().Diagnostics.Single(d => d.Id == "SPIDERLY023");
        Assert.Contains("PlaylistSong", diagnostic.GetMessage());
        Assert.Contains("no data column without [ReadOnly] or [SystemColumn]", diagnostic.GetMessage());
        Assert.Contains("simple many-to-many", diagnostic.GetMessage());
    }

    [Fact]
    public Task JunctionWithMultipleAdditionalFields_UpdateGuardsRequiredFieldsWith422NotNullCrash()
    {
        const string source = """
            using System.Collections.Generic;

            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Course : BusinessObject<long>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    [ComplexManyToManyList]
                    public virtual List<CourseStudent> CourseStudents { get; } = new();
                }

                [SpiderlyEntity]
                public class Student : BusinessObject<long>
                {
                    [DisplayName]
                    [Required]
                    public string Name { get; set; }

                    public virtual List<CourseStudent> CourseStudents { get; } = new();
                }

                [M2M]
                [SpiderlyEntity]
                public class CourseStudent
                {
                    public long CourseId { get; set; }
                    [M2MWithMany(nameof(Course.CourseStudents))]
                    public virtual Course Course { get; set; }

                    public long StudentId { get; set; }
                    [M2MWithMany(nameof(Student.CourseStudents))]
                    public virtual Student Student { get; set; }

                    public int Grade { get; set; }

                    public string Note { get; set; }
                }
            }
            """;

        var driver = GeneratorTestHarness.Run<ServicesGenerator>(source);
        return Verify(driver);
    }
}
