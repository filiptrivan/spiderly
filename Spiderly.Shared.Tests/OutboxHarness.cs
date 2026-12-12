using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The outbox as an app wires it, over a real relational database: a SQLite file (each context opens its own
    /// connection, as on PostgreSQL, so the lease's atomic update and a transaction's isolation run for real), the
    /// commit interceptor on every context, the instant sender, the message sender and the sweep. The tests start the
    /// instant sender themselves (<see cref="StartInstantSenderAsync"/>), so a test can read what a commit handed over
    /// before any send runs.
    /// </summary>
    internal sealed class OutboxHarness : IAsyncDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"spiderly-outbox-{Guid.NewGuid():N}.db");
        private readonly ServiceProvider _services;
        private bool _started;

        public OutboxHarness(params IOutboxHandler[] handlers) : this(null, null, handlers) { }

        public OutboxHarness(TimeProvider? clock, OutboxOptions? options, params IOutboxHandler[] handlers)
        {
            string connectionString = new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString();

            ServiceCollection services = new();
            services.AddLogging(b => b.AddProvider(Logs).SetMinimumLevel(LogLevel.Debug));
            services.AddSingleton(clock ?? TimeProvider.System);
            services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options ?? new OutboxOptions()));
            foreach (IOutboxHandler handler in handlers)
                services.AddSingleton(handler);
            services.AddSingleton<OutboxInstantSender<TestOutboxMessage>>();
            services.AddSingleton<OutboxCommitInterceptor<TestOutboxMessage>>();
            services.AddScoped<OutboxMessageSender<TestOutboxMessage>>();
            services.AddScoped<OutboxDispatcherJob<TestOutboxMessage>>();
            services.AddScoped<IOutbox, Outbox<TestOutboxMessage>>();
            services.AddDbContext<IApplicationDbContext, TestDbContext>((sp, o) => o
                .UseSqlite(connectionString)
                .AddInterceptors(sp.GetRequiredService<OutboxCommitInterceptor<TestOutboxMessage>>()));
            _services = services.BuildServiceProvider();

            using IServiceScope scope = _services.CreateScope();
            ((DbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()).Database.EnsureCreated();
        }

        public RecordingLoggerProvider Logs { get; } = new();

        public OutboxInstantSender<TestOutboxMessage> InstantSender
            => _services.GetRequiredService<OutboxInstantSender<TestOutboxMessage>>();

        public IServiceScope CreateScope() => _services.CreateScope();

        public IServiceScopeFactory ScopeFactory => _services.GetRequiredService<IServiceScopeFactory>();

        public async Task StartInstantSenderAsync()
        {
            await InstantSender.StartAsync(CancellationToken.None);
            _started = true;
        }

        /// <summary>Stages one message on a fresh context and saves it, with no explicit transaction. Returns its id.</summary>
        public async Task<long> CommitAsync(string handlerCode, object? payload = null)
        {
            using IServiceScope scope = CreateScope();
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(handlerCode, payload ?? new { });
            IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            await context.SaveChangesAsync();
            return context.ChangeTracker.Entries<TestOutboxMessage>().Single().Entity.Id;
        }

        /// <summary>Inserts a row as it stands, bypassing the instant send (no interceptor runs on this context).</summary>
        public async Task<long> SeedAsync(
            string handlerCode,
            string payload = "{}",
            DateTime? dispatchedAt = null,
            int attemptCount = 0,
            DateTime? nextAttemptAt = null,
            DateTime? leasedUntil = null)
        {
            using TestDbContext context = new(new DbContextOptionsBuilder<TestDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString()).Options);
            TestOutboxMessage row = new()
            {
                HandlerCode = handlerCode,
                Payload = payload,
                CreatedAt = DateTime.UtcNow,
                DispatchedAt = dispatchedAt,
                AttemptCount = attemptCount,
                NextAttemptAt = nextAttemptAt,
                LeasedUntil = leasedUntil,
            };
            context.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>The row as the database holds it now.</summary>
        public async Task<TestOutboxMessage> ReadAsync(long id)
        {
            using IServiceScope scope = CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()
                .DbSet<TestOutboxMessage>().AsNoTracking().SingleAsync(x => x.Id == id);
        }

        public async Task SweepAsync()
        {
            using IServiceScope scope = CreateScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcherJob<TestOutboxMessage>>().ProcessAsync();
        }

        /// <summary>Waits until the row is sent (its bookkeeping saved), or fails after 10 s.</summary>
        public async Task<TestOutboxMessage> WaitUntilSentAsync(long id)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (true)
            {
                TestOutboxMessage row = await ReadAsync(id);
                if (row.DispatchedAt != null)
                    return row;
                await Task.Delay(20, timeout.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_started)
                await InstantSender.StopAsync(CancellationToken.None);
            await _services.DisposeAsync();
            File.Delete(_path);
        }
    }

    internal sealed class TestOutboxMessage : IOutboxMessage
    {
        public long Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public string HandlerCode { get; set; } = "";
        public string Payload { get; set; } = "";
        public DateTime? DispatchedAt { get; set; }
        public int AttemptCount { get; set; }
        public DateTime? LastAttemptedAt { get; set; }
        public string? LastError { get; set; }
        public DateTime? NextAttemptAt { get; set; }
        public DateTime? LeasedUntil { get; set; }
        public long? DismissedByUserId { get; set; }
    }

    internal sealed class TestDbContext : DbContext, IApplicationDbContext
    {
        public TestDbContext(DbContextOptions options) : base(options) { }

        public DbSet<TestOutboxMessage> OutboxMessages => Set<TestOutboxMessage>();

        public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();
    }

    /// <summary>Records each handled payload; <see cref="Gate"/>, when set, holds each call until the test opens it.</summary>
    internal sealed class RecordingHandler : IOutboxHandler
    {
        public RecordingHandler(string code) => Code = code;
        public string Code { get; }
        public ConcurrentQueue<string> ReceivedPayloads { get; } = new();
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Gate { get; set; }

        public async Task HandleAsync(string payload, CancellationToken cancellationToken)
        {
            ReceivedPayloads.Enqueue(payload);
            Entered.TrySetResult();
            if (Gate != null)
                await Gate.Task;
        }
    }

    internal sealed class ThrowingHandler : IOutboxHandler
    {
        public ThrowingHandler(string code) => Code = code;
        public string Code { get; }

        public Task HandleAsync(string payload, CancellationToken cancellationToken)
            => throw new InvalidOperationException("boom");
    }

    internal sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
        public void Dispose() { }

        private sealed class Logger(RecordingLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => provider.Entries.Enqueue((logLevel, category, formatter(state, exception)));
        }
    }
}
