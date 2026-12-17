using System.Collections.Generic;
using System.Linq;
using Spiderly.SourceGenerators.Angular;
using Spiderly.SourceGenerators.Models;

namespace Spiderly.SourceGenerators.Tests.Generators;

// The base details file once imported every DTO of a namespace on one line (in one app 654 names, a line of
// 6,612 characters), so two changes that each added a DTO conflicted on that line (umbrella ADR 0385,
// decision 8). The imports now hold only the names the components use, sorted, one on each line.
public class NgDetailsImportTests
{
    private static SpiderlyClass Entity(string name) =>
        new() { Name = name, Namespace = "App.Business.Entities", BaseType = "BusinessObject<long>", Properties = new() };

    private static SpiderlyClass Dto(string name) =>
        new() { Name = name, Namespace = "App.Business.DTO", Properties = new() };

    private static string Imports(string components, List<SpiderlyClass> dtos, List<SpiderlyClass> entities) =>
        NgDetailsImportGenerator.GetImports(components, dtos, entities, entities);

    [Fact]
    public void ADtoNoComponentUses_IsNotImported()
    {
        string imports = Imports(
            "export class ProductBaseDetailsComponent { saveBody: ProductSaveBody; dto: PriceRuleRow; }",
            new() { Dto("PriceRuleRowDTO"), Dto("UnusedReportDTO") },
            new() { Entity("Product") });

        Assert.Contains("    PriceRuleRow,\n", imports);
        Assert.Contains("    ProductSaveBody,\n", imports);
        Assert.DoesNotContain("UnusedReport", imports);
        Assert.DoesNotContain("ProductMainUIForm", imports);
    }

    [Fact]
    public void TwoUsedNames_StandOnTwoLines_InSortedOrder()
    {
        string imports = Imports(
            "let b: Zebra; let a: Apple;",
            new() { Dto("ZebraDTO"), Dto("AppleDTO") },
            new());

        Assert.Contains(
            """
            import {
                Apple,
                Zebra,
            } from '../entities/entities.generated';
            """,
            imports);
    }

    [Fact]
    public void TheStaticImports_HoldOnlyTheUsedNames_OneOnEachLine()
    {
        string imports = Imports(
            "@Output() onSave = new EventEmitter<void>(); x: Observable<Namebook>;",
            new(),
            new());

        Assert.Contains(
            """
            import {
                EventEmitter,
                Output,
            } from '@angular/core';
            """,
            imports);
        Assert.Contains("    Namebook,\n} from 'spiderly';", imports);
        Assert.DoesNotContain("TemplateRef", imports);
        Assert.DoesNotContain("primeng/dropdown", imports);
        Assert.All(imports.Split('\n'), line => Assert.True(line.Length < 80, line));
    }

    // A name inside a longer identifier is no use of it: `ProductSaveBody` uses neither `Product` nor `SaveBody`.
    [Fact]
    public void ANameInsideALongerIdentifier_IsNoUse()
    {
        string imports = Imports(
            "x: ProductSaveBody;",
            new(),
            new() { Entity("Product") });

        Assert.Contains("    ProductSaveBody,\n", imports);
        Assert.DoesNotContain("    Product,\n", imports);
    }

    [Fact]
    public void TheSameInput_GivesTheSameBytesTwice()
    {
        string components = "a: Banana; b: Apple; c: ProductMainUIForm; d: Product; @Input() x; of(1);";
        List<SpiderlyClass> dtos() => new() { Dto("BananaDTO"), Dto("AppleDTO"), Dto("CherryDTO") };
        List<SpiderlyClass> entities() => new() { Entity("Product"), Entity("Order") };

        string first = Imports(components, dtos(), entities());
        string second = Imports(components, dtos().AsEnumerable().Reverse().ToList(), entities().AsEnumerable().Reverse().ToList());

        Assert.Equal(first, second);
    }
}
