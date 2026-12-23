using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Spiderly.Shared.DTO;
using Spiderly.SourceGenerators.Net;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// EXECUTES the generated <c>Build</c> against a real EF provider (Sqlite in-memory) — the layer the
/// text-pin tests structurally cannot see. Two shipped defects motivated it, both invisible to "the
/// generated text contains line X": <c>ApplySort</c>'s runtime-type guard that could never fire on a
/// real provider, and the Id tie-breaker running <c>isFirst: false</c> after a client sort matched no
/// case (2026-08-10, a production 500 on any unknown sort field: <c>QueryableExtensionsApplySortTests</c>).
/// <para>
/// The provider must be EF, not <c>EnumerableQuery</c>: <c>Build</c> ends in <c>CountAsync()</c>,
/// which needs an async query provider. Compilation + emit happen once (<see cref="Lazy{T}"/>) via
/// <see cref="GeneratedCodeCompilationHarness.EmitAndLoad(IIncrementalGenerator, string[])"/>: only
/// <see cref="PaginatedResultGenerator"/>, which writes <c>Build</c>, over one purpose-built scalar-only
/// entity alone, so the EF model registers just it.
/// </para>
/// </summary>
internal static class GeneratedBuildRuntimeHarness
{
    internal sealed record ProbeRow(int Id, string Title, int Rank);

    internal sealed record BuildOutcome(int TotalRecords, IReadOnlyList<ProbeRow> Rows);

    private const string EntityName = "SortProbeRow";

    private const string EntitySource = $$"""
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.BaseEntities;
        using System.ComponentModel.DataAnnotations;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            public class {{EntityName}} : BusinessObject<int>
            {
                [DisplayName]
                [Required]
                [StringLength(100, MinimumLength = 1)]
                public string Title { get; set; } = null!;

                public int Rank { get; set; }
            }
        }
        """;

    // FilterDTO, BusinessException and PaginatedResult<T> bind by identity: see EmitAndLoad.
    private static readonly Lazy<Assembly> Emitted = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(new PaginatedResultGenerator(), EntitySource));

    private static readonly Lazy<Type> EntityType = new(() =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.Business.Entities.{EntityName}")
            ?? throw new InvalidOperationException($"{EntityName} not found in the emitted assembly."));

    private static readonly Lazy<MethodInfo> BuildMethod = new(() =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.Business.Filtering.PaginatedResultGenerator")!
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "Build" && m.GetParameters()[0].ParameterType.GenericTypeArguments[0] == EntityType.Value));

    /// <summary>
    /// Seeds <paramref name="rows"/> (Ids are assigned 1..N in order), runs the generated
    /// <c>Build</c> with <paramref name="filterDTO"/>, and materializes the resulting query. Exceptions
    /// thrown by <c>Build</c> surface unwrapped — the async state machine faults the returned task.
    /// The emitted types are public, so member access goes through <c>dynamic</c> rather than
    /// hand-rolled <c>PropertyInfo</c> lookups.
    /// </summary>
    internal static async Task<BuildOutcome> RunBuildAsync(FilterDTO filterDTO, params (string Title, int Rank)[] rows)
    {
        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();

        DbContextOptions<ProbeDbContext> options = new DbContextOptionsBuilder<ProbeDbContext>()
            .UseSqlite(connection)
            .Options;

        using ProbeDbContext context = new(options);
        context.Database.EnsureCreated();

        foreach ((string Title, int Rank) row in rows)
        {
            dynamic entity = Activator.CreateInstance(EntityType.Value)!;
            entity.Title = row.Title;
            entity.Rank = row.Rank;
            context.Add((object)entity);
        }

        context.SaveChanges();

        object queryable = typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(EntityType.Value)
            .Invoke(context, null)!;

        dynamic paginated = await (dynamic)BuildMethod.Value.Invoke(null, [queryable, filterDTO])!;

        List<ProbeRow> materialized = new();
        foreach (dynamic row in (IEnumerable)paginated.Query)
            materialized.Add(new ProbeRow((int)row.Id, (string)row.Title, (int)row.Rank));

        return new BuildOutcome((int)paginated.TotalRecords, materialized);
    }

    private sealed class ProbeDbContext : DbContext
    {
        public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity(EntityType.Value);
    }
}
