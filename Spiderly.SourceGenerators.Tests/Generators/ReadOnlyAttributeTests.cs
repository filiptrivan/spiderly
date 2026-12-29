using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Angular;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// [ReadOnly] marks a server-owned property: the client may read it (it stays in the read
/// {Entity}DTO and in the list table), but can never write it. The read DTO is doubly used —
/// it's the GET response AND the write model nested inside {Entity}SaveBodyDTO — so a server-owned
/// scalar can't be removed from the write path by dropping it from the SaveBody DTO (scalars aren't
/// direct SaveBody members; they live in the nested read DTO). [ReadOnly] therefore works by:
///   - skipping the property in generated inbound validation (no unsatisfiable NotEmpty),
///   - emitting a Mapster .Ignore() so a payload can't write it,
///   - keeping it in the read DTO (display + API response),
///   - hiding its editable control in the details form while keeping its table column.
/// Motivating case: a DiscountCode.TimesUsed usage counter, incremented only by backend code.
/// See spiderly#337.
/// </summary>
public class ReadOnlyAttributeTests
{
    // A DiscountCode with an editable Code and a server-owned TimesUsed counter. [Required] on
    // TimesUsed documents the non-null DB column; [ReadOnly] says the client never supplies it.
    // Service + DataMapper markers so the Net save/read + mapper paths generate.
    private const string DiscountCodeWithReadOnlyCounter = """
        using System.Collections.Generic;
        using System.ComponentModel.DataAnnotations;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class DiscountCode : BusinessObject<int>
            {
                [DisplayName]
                [Required]
                [StringLength(50, MinimumLength = 1)]
                public string Code { get; set; }

                [ReadOnly]
                [Required]
                public int TimesUsed { get; set; }
            }
        }

        namespace TestApp.Business.DataMappers
        {
            [SpiderlyDataMapper]
            public partial class Mapper { }
        }

        namespace TestApp.Business.Services
        {
            [SpiderlyService] public class DiscountCodeService : DiscountCodeServiceGenerated { }
        }
        """;

    // A [ReadOnly] property must emit NO inbound FluentValidation rule — not even the NotEmpty that
    // [Required] would otherwise generate. The generated form never sends it, so a rule on it is
    // structurally unsatisfiable (the original spiderly#337 incident: every save 422'd). The
    // editable Code property must still be validated — proves the skip is scoped to [ReadOnly].
    [Fact]
    public void ReadOnly_Property_EmitsNoInboundValidationRule()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<FluentValidationGenerator>(DiscountCodeWithReadOnlyCounter);

        SyntaxTree generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("ValidationRules.generated.cs"));
        string rules = generated.ToString();

        Assert.DoesNotContain("RuleFor(x => x.TimesUsed)", rules);
        Assert.Contains("RuleFor(x => x.Code).NotEmpty()", rules);
    }

    // A [ReadOnly] scalar maps DTO->entity by Mapster convention (same name) unless ignored, so a
    // hand-crafted payload could overwrite the server-owned counter. The generated DTO->entity
    // config must .Ignore() it. (This replaces the hand-written .Ignore() consumers write today.)
    [Fact]
    public void ReadOnly_Property_IgnoredInDtoToEntityMapper()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<MapperGenerator>(DiscountCodeWithReadOnlyCounter);

        SyntaxTree generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("Mapper.generated.cs"));
        string mapper = generated.ToString();

        Assert.Contains(".Ignore(dest => dest.TimesUsed!)", mapper);
    }

    // [ReadOnly] is not [ExcludeFromDTO]: the property stays in the read {Entity}DTO so it's still
    // returned by GET endpoints and shown in the list table. Only the WRITE path is closed.
    [Fact]
    public void ReadOnly_Property_KeptInReadDto()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<EntitiesToDTOGenerator>(DiscountCodeWithReadOnlyCounter);

        SyntaxTree generated = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("DTOList.generated.cs"));
        string dtos = generated.ToString();

        // Force-nullable scalar in the read DTO (GetFormatedDTOPropertyType: int -> int?), [Required]
        // notwithstanding — see that method for why value types stay nullable.
        Assert.Contains("public int? TimesUsed", dtos);
    }

    // A [ReadOnly] scalar has no editable control in the details form: with the write path closed
    // (mapper .Ignore) and no validation, an editable field would silently discard the admin's input.
    // IsIncludedInDetailsUi is the single gate every details-UI sub-generator honors, so excluding it
    // here drops the control everywhere. The value still reaches the admin via the read DTO (list
    // view / API). A plain scalar without [ReadOnly] must still be included — proves the scope.
    [Fact]
    public void ReadOnly_Scalar_ExcludedFromEditableDetailsForm()
    {
        SpiderlyProperty readOnlyProp = new()
        {
            Name = "TimesUsed",
            Type = "int",
            Attributes = new List<SpiderlyAttribute>
            {
                new() { Name = "ReadOnly" },
                new() { Name = "Required" },
            },
        };
        SpiderlyProperty editableProp = new() { Name = "Code", Type = "string" };
        SpiderlyClass entity = new()
        {
            Name = "DiscountCode",
            Properties = new List<SpiderlyProperty> { readOnlyProp, editableProp },
        };

        Assert.False(readOnlyProp.IsIncludedInDetailsUi(entity));
        Assert.True(editableProp.IsIncludedInDetailsUi(entity));
    }

    // A [SystemColumn] save keeps Version, so a form opened before a system write still saves. If the
    // form could write the column, it would put the old value back with no conflict. So the mark
    // closes the write path exactly as [ReadOnly] does.
    private const string SubscriptionWithSystemColumn = """
        using System;
        using System.ComponentModel.DataAnnotations;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Subscription : BusinessObject<int>
            {
                [DisplayName]
                [Required]
                [StringLength(50, MinimumLength = 1)]
                public string PlanName { get; set; }

                [SystemColumn]
                [Required]
                public DateTime LastSyncedAt { get; set; }
            }
        }

        namespace TestApp.Business.DataMappers
        {
            [SpiderlyDataMapper]
            public partial class Mapper { }
        }

        namespace TestApp.Business.Services
        {
            [SpiderlyService] public class SubscriptionService : SubscriptionServiceGenerated { }
        }
        """;

    [Fact]
    public void SystemColumn_Property_IgnoredInDtoToEntityMapper()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<MapperGenerator>(SubscriptionWithSystemColumn);

        string mapper = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("Mapper.generated.cs")).ToString();

        Assert.Contains(".Ignore(dest => dest.LastSyncedAt!)", mapper);
        Assert.DoesNotContain(".Ignore(dest => dest.PlanName!)", mapper);
    }

    [Fact]
    public void SystemColumn_Property_EmitsNoInboundValidationRule()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<FluentValidationGenerator>(SubscriptionWithSystemColumn);

        string rules = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("ValidationRules.generated.cs")).ToString();

        Assert.DoesNotContain("RuleFor(x => x.LastSyncedAt)", rules);
        Assert.Contains("RuleFor(x => x.PlanName).NotEmpty()", rules);
    }

    [Fact]
    public void SystemColumn_Scalar_ExcludedFromEditableDetailsForm()
    {
        SpiderlyProperty systemColumn = new()
        {
            Name = "LastSyncedAt",
            Type = "DateTime?",
            Attributes = new List<SpiderlyAttribute> { new() { Name = "SystemColumn" } },
        };
        SpiderlyClass entity = new()
        {
            Name = "Subscription",
            Properties = new List<SpiderlyProperty> { systemColumn },
        };

        Assert.False(systemColumn.IsIncludedInDetailsUi(entity));
    }

    // A mark on either half of a link closes both (PropertyAttributeExtensions.IsServerOwned). [Required] on
    // the unmarked half documents the column, and a rule for it would refuse every save.
    private const string MembershipWithServerOwnedLinks = """
        using System.Collections.Generic;
        using System.ComponentModel.DataAnnotations;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Club : BusinessObject<int>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                public virtual List<Membership> Memberships { get; } = new();
                public virtual List<Membership> SponsoredMemberships { get; } = new();
                public virtual List<Membership> OpenMemberships { get; } = new();
            }

            [SpiderlyEntity]
            public class Membership : BusinessObject<int>
            {
                [Required]
                public int ClubId { get; set; }
                [ReadOnly]
                [WithMany(nameof(Club.Memberships))]
                public virtual Club Club { get; set; }

                [ReadOnly]
                public int SponsorId { get; set; }
                [Required]
                [WithMany(nameof(Club.SponsoredMemberships))]
                public virtual Club Sponsor { get; set; }

                public int OpenId { get; set; }
                [Required]
                [WithMany(nameof(Club.OpenMemberships))]
                public virtual Club Open { get; set; }
            }
        }
        """;

    [Fact]
    public void A_mark_on_either_half_of_a_link_emits_no_inbound_validation_rule()
    {
        GeneratorDriver driver = GeneratorTestHarness.Run<FluentValidationGenerator>(MembershipWithServerOwnedLinks);

        string rules = driver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("ValidationRules.generated.cs")).ToString();

        Assert.DoesNotContain("RuleFor(x => x.ClubId)", rules);
        Assert.DoesNotContain("RuleFor(x => x.SponsorId)", rules);
        Assert.Contains("RuleFor(x => x.OpenId).NotEmpty()", rules);
    }

    [Fact]
    public void A_link_whose_explicit_foreign_key_is_marked_gets_no_control_in_the_details_form()
    {
        SpiderlyProperty key = new()
        {
            Name = "SponsorId",
            Type = "int",
            Attributes = new List<SpiderlyAttribute> { new() { Name = "ReadOnly" } },
        };
        SpiderlyProperty link = new()
        {
            Name = "Sponsor",
            Type = "Club",
            Attributes = new List<SpiderlyAttribute> { new() { Name = "WithMany", Value = "SponsoredMemberships" } },
        };

        Assert.False(link.IsIncludedInDetailsUi(new SpiderlyClass { Name = "Membership", Properties = new List<SpiderlyProperty> { key, link } }));
        // The control: the same link with no marked key keeps its dropdown.
        Assert.True(link.IsIncludedInDetailsUi(new SpiderlyClass { Name = "Membership", Properties = new List<SpiderlyProperty> { link } }));
    }

    // The parent's save writes an ordered child's parent link through the child's body, which a mark closes.
    [Theory]
    [InlineData("[ReadOnly]", "", "[UIOrderedOneToMany]", true)]
    [InlineData("", "[ReadOnly]", "[UIOrderedOneToMany]", true)]
    [InlineData("", "", "[UIOrderedOneToMany]", false)]
    [InlineData("[ReadOnly]", "", "", false)]
    public void Only_a_marked_parent_link_of_an_ordered_child_is_refused(string linkMark, string keyMark, string listMark, bool refused)
    {
        string source = $$"""
            using System.Collections.Generic;

            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Shelf : BusinessObject<int>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    {{listMark}}
                    public virtual List<ShelfItem> Items { get; } = new();
                }

                [SpiderlyEntity]
                public class ShelfItem : BusinessObject<int>
                {
                    [DisplayName]
                    public string Name { get; set; }

                    public int OrderNumber { get; set; }

                    {{keyMark}}
                    public int ShelfId { get; set; }
                    {{linkMark}}
                    [Required]
                    [WithMany(nameof(Shelf.Items))]
                    public virtual Shelf Shelf { get; set; }
                }
            }
            """;

        Diagnostic[] diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(source).GetRunResult().Diagnostics.ToArray();

        Assert.Equal(refused ? ["SPIDERLY035"] : [], diagnostics.Select(x => x.Id));
        Assert.All(diagnostics, x => Assert.Contains("'ShelfItem.Shelf'", x.GetMessage()));
    }
}
