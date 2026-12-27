using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Spiderly.Security.Interfaces;
using Spiderly.Shared.Attributes.Entity;
using Spiderly.Shared.BaseEntities;

namespace Spiderly.Infrastructure.Tests
{
    /// <summary>
    /// Behavioral coverage for <see cref="ApplicationDbContext{TUser}"/>'s audit stamping and
    /// optimistic-concurrency versioning — the framework's most load-bearing runtime behavior,
    /// previously pinned by nothing (every other test hand-rolls a bypass context). The fixture
    /// derives from the REAL context so the SaveChanges override is exercised, over SQLite so the
    /// concurrency-token WHERE clause and the CreatedAt IsModified pin are verified at the SQL level.
    /// </summary>
    [Trait("Size", "medium")]
    public class AuditStampingTests
    {
        [Fact]
        public async Task Insert_with_explicit_historical_CreatedAt_is_preserved()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            DateTime historical = new(2020, 5, 5, 8, 30, 0, DateTimeKind.Utc);

            long id;
            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity entity = new() { CreatedAt = historical };
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
            }

            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity reloaded = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.Equal(historical, reloaded.CreatedAt);
            }
        }

        [Fact]
        public async Task Insert_with_default_CreatedAt_is_stamped_now()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();

            DateTime before = DateTime.UtcNow;
            long id;
            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity entity = new();
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
            }
            DateTime after = DateTime.UtcNow;

            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity reloaded = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.InRange(reloaded.CreatedAt, before, after);
                Assert.InRange(reloaded.ModifiedAt, before, after);
                Assert.Equal(1, reloaded.Version);
            }
        }

        [Fact]
        public async Task Stamps_read_the_TimeProvider_registered_in_DI()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            // Far from the machine's clock, so stamping from it can never pass by coincidence.
            DateTime createdAt = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            FakeTimeProvider clock = new(new DateTimeOffset(createdAt));
            using ServiceProvider services = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddDbContext<TestDbContext>(options => options.UseSqlite(connection))
                .BuildServiceProvider();

            long id;
            using (IServiceScope scope = services.CreateScope())
            {
                TestDbContext ctx = scope.ServiceProvider.GetRequiredService<TestDbContext>();
                ctx.Database.EnsureCreated();
                AuditEntity entity = new();
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
            }

            using (IServiceScope scope = services.CreateScope())
            {
                AuditEntity reloaded = await scope.ServiceProvider.GetRequiredService<TestDbContext>()
                    .Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.Equal(createdAt, reloaded.CreatedAt);
                Assert.Equal(createdAt, reloaded.ModifiedAt);
            }

            clock.Advance(TimeSpan.FromHours(1));

            using (IServiceScope scope = services.CreateScope())
            {
                TestDbContext ctx = scope.ServiceProvider.GetRequiredService<TestDbContext>();
                AuditEntity entity = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                ctx.Entry(entity).State = EntityState.Modified;
                await ctx.SaveChangesAsync();
            }

            using (IServiceScope scope = services.CreateScope())
            {
                AuditEntity reloaded = await scope.ServiceProvider.GetRequiredService<TestDbContext>()
                    .Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.Equal(createdAt, reloaded.CreatedAt);
                Assert.Equal(createdAt.AddHours(1), reloaded.ModifiedAt);
            }
        }

        [Fact]
        public async Task A_context_built_outside_the_container_stamps_the_clock_its_options_carry()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            DateTime createdAt = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            using ServiceProvider clockOnly = new ServiceCollection()
                .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(createdAt)))
                .BuildServiceProvider();

            using TestDbContext ctx = new(new DbContextOptionsBuilder<TestDbContext>()
                .UseSqlite(connection)
                .UseApplicationServiceProvider(clockOnly)
                .Options);
            ctx.Database.EnsureCreated();
            AuditEntity entity = new();
            ctx.Set<AuditEntity>().Add(entity);
            await ctx.SaveChangesAsync();

            Assert.Equal(createdAt, entity.CreatedAt);
            Assert.Equal(createdAt, entity.ModifiedAt);
        }

        [Fact]
        public async Task Update_cannot_change_CreatedAt_and_bumps_ModifiedAt_and_Version()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();

            long id;
            DateTime stampedCreatedAt;
            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity entity = new();
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
                stampedCreatedAt = entity.CreatedAt;
            }

            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity entity = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                // A caller trying to move CreatedAt on update must be ignored (the Modified branch
                // pins it as not-modified); ModifiedAt/Version still advance.
                entity.CreatedAt = new DateTime(1999, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                await ctx.SaveChangesAsync();
            }

            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity reloaded = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.Equal(stampedCreatedAt, reloaded.CreatedAt);
                Assert.True(reloaded.ModifiedAt >= stampedCreatedAt);
                Assert.Equal(2, reloaded.Version);
            }
        }

        [Fact]
        public async Task Insert_with_explicit_ModifiedAt_is_overwritten_with_now()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            DateTime historical = new(2020, 5, 5, 8, 30, 0, DateTimeKind.Utc);

            DateTime before = DateTime.UtcNow;
            long id;
            using (TestDbContext ctx = NewContext(connection))
            {
                // ModifiedAt is asymmetric to CreatedAt: it always means "last write in this system",
                // so a caller-supplied value must NOT be preserved on insert.
                AuditEntity entity = new() { CreatedAt = historical, ModifiedAt = historical };
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
            }
            DateTime after = DateTime.UtcNow;

            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity reloaded = await ctx.Set<AuditEntity>().SingleAsync(x => x.Id == id);
                Assert.Equal(historical, reloaded.CreatedAt);
                Assert.InRange(reloaded.ModifiedAt, before, after);
            }
        }

        [Fact]
        public async Task Concurrent_updates_lose_on_stale_Version()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();

            long id;
            using (TestDbContext ctx = NewContext(connection))
            {
                AuditEntity entity = new();
                ctx.Set<AuditEntity>().Add(entity);
                await ctx.SaveChangesAsync();
                id = entity.Id;
            }

            // Two contexts load the same row at Version 1. The first save wins (→ Version 2);
            // the second saves against the now-stale Version 1 → 0 rows matched → concurrency throw.
            // This is the exact mechanism a consuming app's stock-decrement oversell protection rests on.
            using TestDbContext ctxA = NewContext(connection);
            using TestDbContext ctxB = NewContext(connection);

            AuditEntity a = await ctxA.Set<AuditEntity>().SingleAsync(x => x.Id == id);
            AuditEntity b = await ctxB.Set<AuditEntity>().SingleAsync(x => x.Id == id);

            a.ModifiedAt = a.ModifiedAt.AddMinutes(1);
            await ctxA.SaveChangesAsync();

            b.ModifiedAt = b.ModifiedAt.AddMinutes(2);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ctxB.SaveChangesAsync());
        }

        [Fact]
        public async Task A_save_of_only_system_columns_keeps_Version_and_ModifiedAt_and_writes_the_value()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            FakeTimeProvider clock = new(new DateTimeOffset(InsertedAt));
            long id = await InsertMarkedAsync(connection, clock);
            clock.Advance(TimeSpan.FromHours(1));
            DateTime readAt = new(2001, 2, 3, 9, 0, 0, DateTimeKind.Utc);

            using (TestDbContext ctx = NewContext(connection, clock))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                entity.LastReadAt = readAt;
                entity.QueuedAt = readAt;
                await ctx.SaveChangesAsync();
            }

            MarkedEntity reloaded = await ReloadMarkedAsync(connection, id);
            Assert.Equal(readAt, reloaded.LastReadAt);
            Assert.Equal(readAt, reloaded.QueuedAt);
            Assert.Equal(1, reloaded.Version);
            Assert.Equal(InsertedAt, reloaded.ModifiedAt);
        }

        [Fact]
        public async Task A_save_of_a_system_column_and_an_unmarked_column_raises_Version_and_stamps_ModifiedAt()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            FakeTimeProvider clock = new(new DateTimeOffset(InsertedAt));
            long id = await InsertMarkedAsync(connection, clock);
            clock.Advance(TimeSpan.FromHours(1));

            using (TestDbContext ctx = NewContext(connection, clock))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                entity.LastReadAt = InsertedAt.AddMinutes(5);
                entity.Status = "Paid";
                await ctx.SaveChangesAsync();
            }

            MarkedEntity reloaded = await ReloadMarkedAsync(connection, id);
            Assert.Equal("Paid", reloaded.Status);
            Assert.Equal(2, reloaded.Version);
            Assert.Equal(InsertedAt.AddHours(1), reloaded.ModifiedAt);
        }

        [Fact]
        public async Task A_save_of_a_system_column_over_a_row_saved_since_its_read_is_refused()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            long id = await InsertMarkedAsync(connection, new FakeTimeProvider(new DateTimeOffset(InsertedAt)));

            using TestDbContext system = NewContext(connection);
            MarkedEntity read = await system.Set<MarkedEntity>().SingleAsync(x => x.Id == id);

            using (TestDbContext person = NewContext(connection))
            {
                MarkedEntity edited = await person.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                edited.Status = "Paid";
                await person.SaveChangesAsync();
            }

            read.LastReadAt = InsertedAt.AddMinutes(5);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => system.SaveChangesAsync());
        }

        [Fact]
        public async Task A_Version_marked_modified_by_hand_with_no_other_change_is_still_raised()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            FakeTimeProvider clock = new(new DateTimeOffset(InsertedAt));
            long id = await InsertMarkedAsync(connection, clock);
            clock.Advance(TimeSpan.FromHours(1));

            using (TestDbContext ctx = NewContext(connection, clock))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                ctx.Entry(entity).Property(x => x.Version).IsModified = true;
                await ctx.SaveChangesAsync();
            }

            MarkedEntity reloaded = await ReloadMarkedAsync(connection, id);
            Assert.Equal(2, reloaded.Version);
            Assert.Equal(InsertedAt.AddHours(1), reloaded.ModifiedAt);
        }

        [Fact]
        public async Task A_Version_guard_set_by_hand_beside_a_system_column_raises_Version_and_checks_the_Version_it_was_given()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            long id = await InsertMarkedAsync(connection, new FakeTimeProvider(new DateTimeOffset(InsertedAt)));

            // The guard's shape: write the row's Version back, checked against the Version an
            // earlier read had.
            using (TestDbContext ctx = NewContext(connection))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                GuardVersionAsRead(ctx, entity, versionAsRead: 1);
                entity.LastReadAt = InsertedAt.AddMinutes(5);
                await ctx.SaveChangesAsync();
            }

            Assert.Equal(2, (await ReloadMarkedAsync(connection, id)).Version);

            using (TestDbContext ctx = NewContext(connection))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                GuardVersionAsRead(ctx, entity, versionAsRead: 1);
                entity.LastReadAt = InsertedAt.AddMinutes(10);
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ctx.SaveChangesAsync());
            }
        }

        [Fact]
        public async Task A_save_of_a_system_column_and_a_complex_property_raises_Version()
        {
            using SqliteConnection connection = TestContexts.NewOpenConnection();
            long id = await InsertMarkedAsync(connection, new FakeTimeProvider(new DateTimeOffset(InsertedAt)));

            using (TestDbContext ctx = NewContext(connection))
            {
                MarkedEntity entity = await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
                entity.LastReadAt = InsertedAt.AddMinutes(5);
                entity.Location.City = "Lisbon";
                await ctx.SaveChangesAsync();
            }

            MarkedEntity reloaded = await ReloadMarkedAsync(connection, id);
            Assert.Equal("Lisbon", reloaded.Location.City);
            Assert.Equal(2, reloaded.Version);
        }

        private static readonly DateTime InsertedAt = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);

        private static void GuardVersionAsRead(TestDbContext ctx, MarkedEntity entity, int versionAsRead)
        {
            ctx.Entry(entity).Property(x => x.Version).OriginalValue = versionAsRead;
            ctx.Entry(entity).Property(x => x.Version).IsModified = true;
        }

        private static async Task<long> InsertMarkedAsync(SqliteConnection connection, TimeProvider clock)
        {
            using TestDbContext ctx = NewContext(connection, clock);
            MarkedEntity entity = new() { Status = "New" };
            ctx.Set<MarkedEntity>().Add(entity);
            await ctx.SaveChangesAsync();
            return entity.Id;
        }

        private static async Task<MarkedEntity> ReloadMarkedAsync(SqliteConnection connection, long id)
        {
            using TestDbContext ctx = NewContext(connection);
            return await ctx.Set<MarkedEntity>().SingleAsync(x => x.Id == id);
        }

        private static TestDbContext NewContext(SqliteConnection connection, TimeProvider clock)
        {
            TestDbContext ctx = new(new DbContextOptionsBuilder<TestDbContext>()
                .UseSqlite(connection)
                .UseApplicationServiceProvider(new ClockOnly(clock))
                .Options);
            ctx.Database.EnsureCreated();
            return ctx;
        }

        private static TestDbContext NewContext(SqliteConnection connection)
        {
            TestDbContext ctx = new(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options);
            ctx.Database.EnsureCreated();
            return ctx;
        }

        private class AuditEntity : BusinessObject<long>
        {
        }

        private class MarkedEntity : BusinessObject<long>
        {
            public string? Status { get; set; }

            [SystemColumn]
            public DateTime? LastReadAt { get; set; }

            [SystemColumn]
            public DateTime? QueuedAt { get; set; }

            public Place Location { get; set; } = new();
        }

        private class Place
        {
            public string? City { get; set; }
        }

        /// <summary>An application container that holds only the clock, so nothing needs disposing.</summary>
        private sealed class ClockOnly(TimeProvider clock) : IServiceProvider
        {
            public object? GetService(Type serviceType) => serviceType == typeof(TimeProvider) ? clock : null;
        }

        private sealed class TestDbContext : ApplicationDbContext<TestUser>
        {
            public TestDbContext(DbContextOptions options) : base(options) { }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                // Map only the test entities — bypass the base's assembly-wide entity discovery and
                // relationship configuration, which need a full consumer model we don't have here.
                modelBuilder.Entity<AuditEntity>();
                modelBuilder.Entity<MarkedEntity>().ComplexProperty(x => x.Location);
            }
        }

    }
}
