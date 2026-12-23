namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The WebAPI project: its controller, and the runner that wires the probe and calls the generated action.
/// </summary>
internal static class SaveProbeWebApiSource
{
    internal const string Text = $$"""
        using System.Data.Common;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.Mvc.Infrastructure;
        using Microsoft.Data.Sqlite;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Diagnostics;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Localization;
        using Microsoft.Extensions.Options;
        using Spiderly.Shared;
        using Spiderly.Shared.Attributes;
        using Spiderly.Shared.Interfaces;
        using Spiderly.Shared.Localization;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.DTO;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.SaveProbe;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Services;
        using {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.Controllers;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.Controllers
        {
            [SpiderlyController]
            public class ShelfController : ShelfBaseController
            {
                public ShelfController(IApplicationDbContext context, IServiceProvider serviceProvider, IStringLocalizer localizer)
                    : base(context, serviceProvider, localizer) { }
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.SaveProbe
        {
            public sealed record ProbeOutcome(int? ActionStatusCode, Exception? Thrown, List<string> Log, int ShelfRows, int ShelfItemRows, int ShelfItemTagRows, int CommandsAfterFailure);

            /// <summary>
            /// Counts the database commands that start after a command failed.
            /// </summary>
            public sealed class CommandsAfterFailure : DbCommandInterceptor
            {
                private bool _failed;

                public int Count { get; private set; }

                public override DbCommand CommandCreated(CommandEndEventData eventData, DbCommand result)
                {
                    if (_failed)
                        Count++;
                    return result;
                }

                public override void CommandFailed(DbCommand command, CommandErrorEventData eventData) => _failed = true;

                public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
                {
                    _failed = true;
                    return Task.CompletedTask;
                }
            }

            public static class SaveProbe
            {
                /// <summary>
                /// Sends a new Shelf named <paramref name="name"/>, with one ordered item for each code, to the
                /// generated SaveShelf action, then counts the rows in a fresh context. Before the save, a shelf
                /// is stored for each of <paramref name="storedShelfNames"/>, and an item for each of
                /// <paramref name="storedItemCodes"/>. When <paramref name="raceItemCode"/> is set, an item with
                /// that code is committed after the first item's Validate read, as a concurrent save would.
                /// Each request runs in its own DI scope with its own context, as in an app.
                /// </summary>
                public static async Task<ProbeOutcome> RunAsync(
                    string name,
                    string[] itemCodes,
                    string[] firstItemTags,
                    bool dryRun,
                    string[] storedShelfNames,
                    string[] storedItemCodes,
                    string? raceItemCode)
                {
                    using SqliteConnection connection = new("DataSource=:memory:");
                    connection.Open();

                    DbContextOptions<ProbeDbContext> options = new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options;
                    CommandsAfterFailure commandsAfterFailure = new();
                    DbContextOptions<ProbeDbContext> requestOptions = new DbContextOptionsBuilder<ProbeDbContext>()
                        .UseSqlite(connection)
                        .AddInterceptors(commandsAfterFailure)
                        .Options;

                    using (ProbeDbContext seedContext = new(options))
                    {
                        seedContext.Database.EnsureCreated();
                        foreach (string storedName in storedShelfNames)
                            seedContext.Add(new Shelf { Name = storedName, NameKey = storedName.ToLowerInvariant() });
                        await StoreItemsAsync(seedContext, storedItemCodes);
                    }

                    ProbeRace race = new();
                    if (raceItemCode != null)
                    {
                        race.AfterFirstItemValidate = async () =>
                        {
                            using ProbeDbContext concurrentContext = new(options);
                            await StoreItemsAsync(concurrentContext, [raceItemCode]);
                        };
                    }

                    List<string> log = new();
                    ServiceCollection services = new();
                    services.AddSingleton(log);
                    services.AddSingleton(race);
                    services.AddSingleton<IStringLocalizer, PassthroughStringLocalizer>();
                    services.AddScoped<IApplicationDbContext>(_ => new ProbeDbContext(requestOptions));
                    // Excel and authorization are not reached: both probe entities are [DoNotAuthorize].
                    services.AddScoped(sp => new EntityServiceDependencies(
                        sp.GetRequiredService<IApplicationDbContext>(), null!, null!, sp.GetRequiredService<IStringLocalizer>(), sp, Options.Create(new ExcelOptions())));
                    services.AddScoped<ShelfServiceGenerated, ShelfProbeService>();
                    services.AddScoped<ShelfItemServiceGenerated, ShelfItemProbeService>();
                    services.AddScoped<ShelfItemTagServiceGenerated>();
                    using ServiceProvider rootProvider = services.BuildServiceProvider();
                    await using AsyncServiceScope requestScope = rootProvider.CreateAsyncScope();
                    IServiceProvider provider = requestScope.ServiceProvider;
                    IApplicationDbContext context = provider.GetRequiredService<IApplicationDbContext>();

                    ShelfSaveBodyDTO body = new()
                    {
                        ShelfDTO = new ShelfDTO { Name = name },
                        OrderedItemsSaveBodyDTO = itemCodes
                            .Select((code, i) => new ShelfItemSaveBodyDTO
                            {
                                ShelfItemDTO = new ShelfItemDTO { Code = code },
                                OrderedTagsSaveBodyDTO = (i == 0 ? firstItemTags : [])
                                    .Select(label => new ShelfItemTagSaveBodyDTO { ShelfItemTagDTO = new ShelfItemTagDTO { Label = label } })
                                    .ToList(),
                            })
                            .ToList(),
                    };

                    ShelfController controller = new(context, provider, new PassthroughStringLocalizer());

                    int? actionStatusCode = null;
                    Exception? thrown = null;
                    try
                    {
                        ActionResult<ShelfMainUIFormDTO> result = await controller.SaveShelf(body, dryRun);
                        actionStatusCode = result.Result is IStatusCodeActionResult statusResult ? statusResult.StatusCode : 200;
                    }
                    catch (Exception ex)
                    {
                        thrown = ex;
                    }

                    using ProbeDbContext freshContext = new(options);
                    return new ProbeOutcome(
                        actionStatusCode,
                        thrown,
                        log,
                        freshContext.Set<Shelf>().Count(),
                        freshContext.Set<ShelfItem>().Count(),
                        freshContext.Set<ShelfItemTag>().Count(),
                        commandsAfterFailure.Count);
                }

                // Stores each code as an item of its own shelf "Store{n}", committed at once.
                private static async Task StoreItemsAsync(ProbeDbContext context, string[] codes)
                {
                    int shelvesBefore = await context.Set<Shelf>().CountAsync();
                    for (int i = 0; i < codes.Length; i++)
                    {
                        string shelfName = $"S{shelvesBefore + i}";
                        Shelf shelf = new() { Name = shelfName, NameKey = shelfName.ToLowerInvariant() };
                        context.Add(new ShelfItem { Code = codes[i], OrderNumber = 1, Shelf = shelf });
                    }
                    await context.SaveChangesAsync();
                }
            }
        }
        """;
}
