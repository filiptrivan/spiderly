using Spiderly.Shared.Exceptions;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Reflection;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Runs the generated save of a <c>[ComplexManyToManyList]</c> on Sqlite. The save deletes the junction rows and
/// inserts them again, so only a run shows that a <c>[ReadOnly]</c> or <c>[SystemColumn]</c> column keeps its
/// stored value.
/// </summary>
public class ComplexManyToManyListRuntimeTests
{
    /// <summary>The data columns of one junction row. Only <c>Stock</c> has no mark.</summary>
    private sealed record Row(int? Stock, int? Counter, int? Reserved, int? SyncTick);

    private static readonly Row Stored = new(5, 10, 11, 12);

    private static readonly Lazy<Assembly> Emitted = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(ProbeSource));

    [Theory]
    [InlineData(90, 91, 92)]
    [InlineData(null, null, null)]
    public async Task Save_OfAStoredRow_WritesTheOpenColumnAndKeepsTheMarkedColumns(int? counter, int? reserved, int? syncTick)
    {
        Assert.Equal(new Row(6, 10, 11, 12), await SaveAsync(Stored, new Row(6, counter, reserved, syncTick)));
    }

    /// <summary>The entity gives <c>Counter</c> the default 7.</summary>
    [Theory]
    [InlineData(90, 91, 92)]
    [InlineData(null, null, null)]
    public async Task Save_OfANewRow_GivesTheMarkedColumnsTheEntitysDefaults(int? counter, int? reserved, int? syncTick)
    {
        Assert.Equal(new Row(6, 7, null, null), await SaveAsync(null, new Row(6, counter, reserved, syncTick)));
    }

    [Fact]
    public async Task Save_OfAStoredRowWithNoOpenValue_DeletesTheRow()
    {
        Assert.Null(await SaveAsync(Stored, Stored with { Stock = null }));
    }

    /// <summary>
    /// The row that the database holds after a depot whose junction row is <paramref name="stored"/> (null for no
    /// row) is saved with <paramref name="posted"/>. A refused save throws <see cref="SpiderlyValidationException"/>.
    /// </summary>
    private static async Task<Row?> SaveAsync(Row? stored, Row posted)
    {
        MethodInfo save = Emitted.Value
            .GetType($"{GeneratedCodeCompilationHarness.AppName}.Business.Probe.JunctionProbe")!
            .GetMethod("SaveAsync")!;

        int?[]? row = await (Task<int?[]?>)save.Invoke(null, [stored == null ? null : Values(stored), Values(posted)])!;

        return row == null ? null : new Row(row[0], row[1], row[2], row[3]);
    }

    private static int?[] Values(Row row) => [row.Stock, row.Counter, row.Reserved, row.SyncTick];

    private const string ProbeSource = $$"""
        using Microsoft.Data.Sqlite;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Metadata;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Options;
        using Spiderly.Infrastructure;
        using Spiderly.Shared;
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.Attributes.Entity.UI;
        using Spiderly.Shared.BaseEntities;
        using Spiderly.Shared.Interfaces;
        using System.ComponentModel.DataAnnotations;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.DTO;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Services;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            [DoNotAuthorize]
            public class Depot : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; } = null!;

                [ComplexManyToManyList]
                public virtual List<DepotArticle> DepotArticles { get; } = new();
            }

            [SpiderlyEntity]
            [DoNotAuthorize]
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

                [ReadOnly]
                public int Counter { get; set; } = 7;

                [ReadOnly]
                public int? Reserved { get; set; }

                [SystemColumn]
                public int? SyncTick { get; set; }
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Probe
        {
            public sealed class DepotProbeService : DepotServiceGenerated
            {
                private readonly IApplicationDbContext _context;

                public DepotProbeService(EntityServiceDependencies deps, IApplicationDbContext context) : base(deps) => _context = context;

                // The generated update only adds the rows to the change tracker.
                protected override async Task OnAfterSaveDepotAndReturnMainUIFormDTO(DepotSaveBodyDTO saveBodyDTO, DepotMainUIFormDTO result) =>
                    await _context.SaveChangesAsync();
            }

            public sealed class ProbeDbContext : DbContext, IApplicationDbContext
            {
                public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

                public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

                // The relationship passes of ApplicationDbContext.OnModelCreating, in its order.
                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    modelBuilder.Entity<Depot>();
                    modelBuilder.Entity<Article>();
                    modelBuilder.Entity<DepotArticle>();
                    List<IMutableEntityType> entityTypes = modelBuilder.Model.GetEntityTypes().ToList();
                    entityTypes.ConfigureManyToManyRelationships(modelBuilder);
                    entityTypes.ConfigureManyToOneRelationships(modelBuilder);
                    entityTypes.ConfigureOneToOneRelationships(modelBuilder);
                }
            }

            public static class JunctionProbe
            {
                public static async Task<int?[]?> SaveAsync(int?[]? stored, int?[] posted)
                {
                    using SqliteConnection connection = new("DataSource=:memory:");
                    connection.Open();
                    DbContextOptions<ProbeDbContext> options = new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options;

                    Depot depot = new() { Name = "Saved" };
                    // Its row has the same article, so a read of another depot's row shows.
                    Depot otherDepot = new() { Name = "Other" };
                    Article article = new() { Name = "Article" };
                    using (ProbeDbContext seed = new(options))
                    {
                        seed.Database.EnsureCreated();
                        seed.AddRange(otherDepot, depot, article);
                        seed.SaveChanges();
                        seed.Add(new DepotArticle { DepotId = otherDepot.Id, ArticleId = article.Id, Stock = 1, Counter = 2, Reserved = 3, SyncTick = 4 });
                        if (stored != null)
                            seed.Add(new DepotArticle { DepotId = depot.Id, ArticleId = article.Id, Stock = stored[0]!.Value, Counter = stored[1]!.Value, Reserved = stored[2], SyncTick = stored[3] });
                        seed.SaveChanges();
                    }

                    using (ProbeDbContext context = new(options))
                    {
                        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
                        EntityServiceDependencies deps = new(context, null!, null!, null!, provider, Options.Create(new ExcelOptions()));
                        await new DepotProbeService(deps, context).SaveDepotAndReturnMainUIFormDTO(
                            new DepotSaveBodyDTO
                            {
                                DepotDTO = new DepotDTO { Id = depot.Id, Version = depot.Version, Name = depot.Name },
                                DepotArticles = [new DepotArticleDTO { ArticleId = article.Id, Stock = posted[0], Counter = posted[1], Reserved = posted[2], SyncTick = posted[3] }],
                            },
                            false,
                            false);
                    }

                    using ProbeDbContext fresh = new(options);
                    DepotArticle? row = await fresh.Set<DepotArticle>().AsNoTracking().SingleOrDefaultAsync(x => x.DepotId == depot.Id);
                    return row == null ? null : [row.Stock, row.Counter, row.Reserved, row.SyncTick];
                }
            }
        }
        """;
}
