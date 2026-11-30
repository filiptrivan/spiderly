namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The Business project of the save probe that <see cref="GeneratedSaveRuntimeHarness"/> compiles: its
/// entities, a probe service for each that logs every hook, and its DbContext.
/// </summary>
internal static class SaveProbeBusinessSource
{
    internal const string Text = $$"""
        using Microsoft.EntityFrameworkCore;
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.Attributes.Entity.UI;
        using Spiderly.Shared.BaseEntities;
        using Spiderly.Shared.Exceptions;
        using Spiderly.Shared.Interfaces;
        using System.ComponentModel.DataAnnotations;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.DTO;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Services;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            [DoNotAuthorize]
            public class Shelf : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [StringLength(5, MinimumLength = 1)]
                public string Name { get; set; } = null!;

                // A derived column under a unique index that no Validate rule covers: the write fills it
                // from Name, so a clash points at Name, which the body holds.
                [ExcludeFromDTO]
                [DerivedFrom(nameof(Name))]
                public string? NameKey { get; set; }

                [UIOrderedOneToMany]
                public virtual List<ShelfItem> Items { get; } = new();
            }

            [SpiderlyEntity]
            [DoNotAuthorize]
            public class ShelfItem : BusinessObject<long>
            {
                [UIDoNotGenerate]
                [Required]
                public int OrderNumber { get; set; }

                [DisplayName]
                [Required]
                [StringLength(5, MinimumLength = 1)]
                public string Code { get; set; } = null!;

                public long ShelfId { get; set; }
                [Required]
                [CascadeDelete]
                [WithMany(nameof(Shelf.Items))]
                public virtual Shelf Shelf { get; set; } = null!;

                [UIOrderedOneToMany]
                public virtual List<ShelfItemTag> Tags { get; } = new();
            }

            // A grandchild: the ordered list of an ordered item, so a pointer nests two lists deep.
            [SpiderlyEntity]
            [DoNotAuthorize]
            public class ShelfItemTag : BusinessObject<long>
            {
                [UIDoNotGenerate]
                [Required]
                public int OrderNumber { get; set; }

                [DisplayName]
                [Required]
                [StringLength(5, MinimumLength = 1)]
                public string Label { get; set; } = null!;

                public long ShelfItemId { get; set; }
                [Required]
                [CascadeDelete]
                [WithMany(nameof(ShelfItem.Tags))]
                public virtual ShelfItem ShelfItem { get; set; } = null!;
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.SaveProbe
        {
            /// <summary>
            /// Runs once, after the first ValidateShelfItemAsync read: a race commits a holder there.
            /// </summary>
            public sealed class ProbeRace
            {
                public Func<Task>? AfterFirstItemValidate { get; set; }
            }

            public class ShelfProbeService : ShelfServiceGenerated
            {
                private readonly List<string> _log;

                public ShelfProbeService(EntityServiceDependencies deps, List<string> log) : base(deps) => _log = log;

                // Trims, so a padded name passes the generated [StringLength(5)] only when Normalize ran first.
                protected override void NormalizeShelf(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("NormalizeShelf");
                    if (saveBodyDTO.ShelfDTO?.Name != null)
                        saveBodyDTO.ShelfDTO.Name = saveBodyDTO.ShelfDTO.Name.Trim();
                }

                protected override Task<FieldErrors> ValidateShelfAsync(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("ValidateShelfAsync");
                    FieldErrors fieldErrors = new();
                    if (saveBodyDTO.ShelfDTO.Name == "Taken")
                        fieldErrors.Add(JsonPointer.Child(JsonPointer.Child("", nameof(ShelfSaveBodyDTO.ShelfDTO)), nameof(ShelfDTO.Name)), "Another shelf holds this name.");
                    return Task.FromResult(fieldErrors);
                }

                protected override Task OnBeforeSaveShelfAndReturnMainUIFormDTO(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("OnBeforeSaveShelfAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }

                protected override Task OnBeforeShelfIsMapped(ShelfDTO shelfDTO)
                {
                    _log.Add("OnBeforeShelfIsMapped");
                    return Task.CompletedTask;
                }

                protected override Task OnBeforeShelfInsert(Shelf shelf, ShelfDTO shelfDTO)
                {
                    _log.Add("OnBeforeShelfInsert");
                    shelf.NameKey = shelf.Name.ToLowerInvariant();
                    return Task.CompletedTask;
                }

                protected override Task OnAfterSaveShelfAndReturnMainUIFormDTO(ShelfSaveBodyDTO saveBodyDTO, ShelfMainUIFormDTO mainUIFormDTO)
                {
                    _log.Add("OnAfterSaveShelfAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }
            }

            public class ShelfItemProbeService : ShelfItemServiceGenerated
            {
                private readonly List<string> _log;
                private readonly ProbeRace _race;

                public ShelfItemProbeService(EntityServiceDependencies deps, List<string> log, ProbeRace race) : base(deps)
                {
                    _log = log;
                    _race = race;
                }

                protected override void NormalizeShelfItem(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("NormalizeShelfItem");
                    if (saveBodyDTO.ShelfItemDTO?.Code != null)
                        saveBodyDTO.ShelfItemDTO.Code = saveBodyDTO.ShelfItemDTO.Code.ToUpperInvariant();
                }

                // The Validate rule of the unique index on Code: "TAKEN" is refused without a read, any other
                // code when a stored item holds it.
                protected override async Task<FieldErrors> ValidateShelfItemAsync(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("ValidateShelfItemAsync");
                    FieldErrors fieldErrors = new();
                    string code = saveBodyDTO.ShelfItemDTO.Code;
                    // Upper case here proves the item was normalized before its Validate ran.
                    bool taken = code == "TAKEN" || await _deps.Context.DbSet<ShelfItem>().AnyAsync(x => x.Code == code && x.Id != saveBodyDTO.ShelfItemDTO.Id);
                    if (taken)
                        fieldErrors.Add(JsonPointer.Child(JsonPointer.Child("", nameof(ShelfItemSaveBodyDTO.ShelfItemDTO)), nameof(ShelfItemDTO.Code)), "Another item holds this code.");

                    if (_race.AfterFirstItemValidate is Func<Task> race)
                    {
                        _race.AfterFirstItemValidate = null;
                        await race();
                    }

                    return fieldErrors;
                }

                protected override Task OnBeforeSaveShelfItemAndReturnMainUIFormDTO(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("OnBeforeSaveShelfItemAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }

                protected override Task OnAfterSaveShelfItemAndReturnMainUIFormDTO(ShelfItemSaveBodyDTO saveBodyDTO, ShelfItemMainUIFormDTO mainUIFormDTO)
                {
                    _log.Add("OnAfterSaveShelfItemAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }
            }

            public sealed class ProbeDbContext : DbContext, IApplicationDbContext
            {
                public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

                public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    modelBuilder.Entity<Shelf>().HasIndex(x => x.NameKey).IsUnique();
                    modelBuilder.Entity<ShelfItem>().HasIndex(x => x.Code).IsUnique();
                    modelBuilder.Entity<ShelfItemTag>();
                }
            }
        }
        """;
}
