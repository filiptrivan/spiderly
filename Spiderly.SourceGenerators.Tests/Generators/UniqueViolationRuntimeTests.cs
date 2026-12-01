using Microsoft.AspNetCore.Http;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Text.Json;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// A unique violation of a generated save answers as its validator does. The probe
/// (<see cref="GeneratedSaveRuntimeHarness"/>) has a unique index on <c>ShelfItem.Code</c>, which
/// <c>ValidateShelfItemAsync</c> covers with a read, and one on <c>Shelf.NameKey</c>, a column the write fills
/// from <c>Name</c> under <c>[DerivedFrom(nameof(Name))]</c>, which no Validate rule covers.
/// </summary>
[Collection(MapsterGlobalRulesCollection.Name)]
public class UniqueViolationRuntimeTests
{
    private const string ItemCodePointer = "/orderedItemsSaveBodyDTO/0/shelfItemDTO/code";

    [Fact]
    public async Task A_holder_committed_between_Validate_and_the_write_gets_the_same_422_as_a_plain_clash()
    {
        GeneratedSaveRuntimeHarness.Outcome plain = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1"], dryRun: false, storedItemCodes: ["A1"]);
        GeneratedSaveRuntimeHarness.Outcome race = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1"], dryRun: false, raceItemCode: "A1");

        (int plainStatus, JsonDocument plainBody) = await ExceptionAnswer.HandleAsync(plain.Thrown!);
        (int raceStatus, JsonDocument raceBody) = await ExceptionAnswer.HandleAsync(race.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, raceStatus);
        Assert.Equal(plainStatus, raceStatus);
        Assert.Equal(plainBody.RootElement.ToString(), raceBody.RootElement.ToString());
        Assert.Equal(
            "Another item holds this code.",
            raceBody.RootElement.GetProperty("fieldErrors").GetProperty(ItemCodePointer)[0].GetString());
        // The race save wrote nothing: only the holder's shelf and item are stored.
        Assert.Equal(1, race.ShelfRows);
        Assert.Equal(1, race.ShelfItemRows);
    }

    [Fact]
    public async Task An_index_no_Validate_rule_covers_answers_UniqueValueTaken_under_its_field_with_no_query_after_the_violation()
    {
        // "OAK" passes every validator; its NameKey "oak" clashes with the stored "Oak".
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("OAK", [], dryRun: false, storedShelfNames: ["Oak"]);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal("validation_failed", body.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("UniqueValueTaken", body.RootElement.GetProperty("fieldErrors").GetProperty("/shelfDTO/name")[0].GetString());
        Assert.Equal(0, outcome.CommandsAfterFailure);
    }

    [Fact]
    public async Task DerivedFrom_moves_the_error_key_from_the_derived_column_to_its_source_field()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("OAK", [], dryRun: false, storedShelfNames: ["Oak"]);

        (_, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        // NameKey is the violated column; without [DerivedFrom] the key would be /shelfDTO/nameKey.
        Assert.Equal(["/shelfDTO/name"], ExceptionAnswer.FieldErrorKeys(body));
    }

    [Fact]
    public async Task A_clash_inside_the_body_s_ordered_list_points_at_the_item_s_index()
    {
        // No stored item holds A1, so Validate passes both times; the third item clashes with the first.
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1", "B2", "A1"], dryRun: false);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(["/orderedItemsSaveBodyDTO/2/shelfItemDTO/code"], ExceptionAnswer.FieldErrorKeys(body));
        Assert.Equal(0, outcome.ShelfRows);
        Assert.Equal(0, outcome.ShelfItemRows);
    }

    [Fact]
    public async Task A_failed_save_is_not_retried()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1"], dryRun: false, raceItemCode: "A1");

        Assert.NotNull(outcome.Thrown);
        Assert.Single(outcome.Log, x => x == "OnBeforeShelfInsert");
        Assert.Single(outcome.Log, x => x == "OnBeforeSaveShelfItemAndReturnMainUIFormDTO");
        // The write ran once; Normalize and Validate ran again, once, in the new scope.
        Assert.Equal(2, outcome.Log.Count(x => x == "ValidateShelfItemAsync"));
    }
}
