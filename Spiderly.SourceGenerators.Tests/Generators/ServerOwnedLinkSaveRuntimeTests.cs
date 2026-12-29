using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Reflection;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// A generated save never writes a server-owned link (<c>[ReadOnly]</c>, <c>[SystemColumn]</c>): not from the
/// body's id, and not by clearing it when the body has none. The mark may be on the navigation or on its declared
/// key, since the two are one column. Each test runs the generated <c>SaveBooking</c> on Sqlite, over the lazy
/// loading proxies an app uses, because the clear of a link with no declared key needs the stored link loaded.
/// </summary>
public class ServerOwnedLinkSaveRuntimeTests
{
    private const string Probe = $$"""
        using Microsoft.Data.Sqlite;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Options;
        using Spiderly.Shared;
        using Spiderly.Shared.Attributes.Entity;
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
            public class Desk : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [StringLength(50, MinimumLength = 1)]
                public string Name { get; set; } = null!;

                public virtual List<Booking> OpenBookings { get; } = new();
                public virtual List<Booking> MarkedBookings { get; } = new();
                public virtual List<Booking> MarkedWithKeyBookings { get; } = new();
                public virtual List<Booking> MarkedKeyBookings { get; } = new();
            }

            [SpiderlyEntity]
            [DoNotAuthorize]
            public class Booking : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [StringLength(50, MinimumLength = 1)]
                public string Name { get; set; } = null!;

                [WithMany(nameof(Desk.OpenBookings))]
                public virtual Desk? Open { get; set; }

                [ReadOnly]
                [WithMany(nameof(Desk.MarkedBookings))]
                public virtual Desk? Marked { get; set; }

                public long? MarkedWithKeyId { get; set; }
                [ReadOnly]
                [WithMany(nameof(Desk.MarkedWithKeyBookings))]
                public virtual Desk? MarkedWithKey { get; set; }

                [ReadOnly]
                public long? MarkedKeyId { get; set; }
                [WithMany(nameof(Desk.MarkedKeyBookings))]
                public virtual Desk? MarkedKey { get; set; }
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.LinkProbe
        {
            public sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options) : DbContext(options), IApplicationDbContext
            {
                public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    modelBuilder.Entity<Booking>().HasOne(x => x.Open).WithMany(x => x.OpenBookings);
                    modelBuilder.Entity<Booking>().HasOne(x => x.Marked).WithMany(x => x.MarkedBookings);
                    modelBuilder.Entity<Booking>().HasOne(x => x.MarkedWithKey).WithMany(x => x.MarkedWithKeyBookings).HasForeignKey(x => x.MarkedWithKeyId);
                    modelBuilder.Entity<Booking>().HasOne(x => x.MarkedKey).WithMany(x => x.MarkedKeyBookings).HasForeignKey(x => x.MarkedKeyId);
                }
            }

            public static class LinkProbe
            {
                /// <summary>
                /// Saves a booking whose body names desk <paramref name="bodyDeskId"/> in every link, and answers the
                /// desk each link then stores: Open, Marked, MarkedWithKey, MarkedKey. Desks 1 and 2 exist. An update
                /// saves over a booking whose every link is desk 1.
                /// </summary>
                public static async Task<long?[]> SaveAsync(bool update, long? bodyDeskId)
                {
                    using SqliteConnection connection = new("DataSource=:memory:");
                    connection.Open();
                    DbContextOptions<ProbeDbContext> options = new DbContextOptionsBuilder<ProbeDbContext>()
                        .UseSqlite(connection)
                        .UseLazyLoadingProxies()
                        .Options;

                    BookingDTO body = new()
                    {
                        Name = "Saved",
                        OpenId = bodyDeskId,
                        MarkedId = bodyDeskId,
                        MarkedWithKeyId = bodyDeskId,
                        MarkedKeyId = bodyDeskId,
                    };

                    using (ProbeDbContext seed = new(options))
                    {
                        seed.Database.EnsureCreated();
                        Desk first = new() { Name = "First" };
                        seed.Add(first);
                        await seed.SaveChangesAsync();
                        seed.Add(new Desk { Name = "Second" });
                        await seed.SaveChangesAsync();

                        if (update)
                        {
                            Booking stored = new() { Name = "Stored", Open = first, Marked = first, MarkedWithKey = first, MarkedKey = first };
                            seed.Add(stored);
                            await seed.SaveChangesAsync();
                            body.Id = stored.Id;
                            body.Version = stored.Version;
                        }
                    }

                    using (ProbeDbContext request = new(options))
                    using (ServiceProvider services = new ServiceCollection().BuildServiceProvider())
                    {
                        EntityServiceDependencies deps = new(request, null!, null!, null!, services, Options.Create(new ExcelOptions()));
                        await new BookingServiceGenerated(deps).SaveBooking(body, false, false);
                    }

                    using ProbeDbContext fresh = new(options);
                    Booking saved = await fresh.Set<Booking>().SingleAsync();
                    if (saved.Name != "Saved")
                        throw new InvalidOperationException("The save did not write the booking.");
                    return [saved.Open?.Id, saved.Marked?.Id, saved.MarkedWithKey?.Id, saved.MarkedKey?.Id];
                }
            }
        }
        """;

    private static readonly Lazy<MethodInfo> Save = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(Probe)
        .GetType($"{GeneratedCodeCompilationHarness.AppName}.Business.LinkProbe.LinkProbe")!
        .GetMethod("SaveAsync")!);

    // The open link is the control: the same body does write it.
    [Theory]
    [InlineData(false, 2L, null)]
    [InlineData(true, 2L, 1L)]
    [InlineData(true, null, 1L)]
    public async Task A_save_writes_the_open_link_and_leaves_each_server_owned_link_as_stored(bool update, long? bodyDeskId, long? storedDeskId)
    {
        long?[] links = await (Task<long?[]>)Save.Value.Invoke(null, [update, bodyDeskId])!;

        Assert.Equal([bodyDeskId, storedDeskId, storedDeskId, storedDeskId], links);
    }
}
