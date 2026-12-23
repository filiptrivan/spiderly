using Microsoft.AspNetCore.Http;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Text.Json;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// A generated save runs in three steps: Normalize, Validate (the generated validators, then
/// Validate{Entity}Async) and Write (OnBefore…, the rows, OnAfter…). A dry run runs the first two and stops.
/// Each test sends a body to the generated SaveShelf action and reads the answer, the rows and the hook log
/// (<see cref="GeneratedSaveRuntimeHarness"/>).
/// </summary>
[Collection(GeneratedSaveProbeCollection.Collection)]
public class SaveStepsRuntimeTests
{
    [Fact]
    public async Task A_save_runs_Normalize_the_generated_validators_Validate_OnBefore_the_write_and_OnAfter_in_that_order()
    {
        // "  Oak  " passes the generated [StringLength(5)] only after NormalizeShelf trims it.
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("  Oak  ", ["a1"], dryRun: false);

        Assert.Null(outcome.Thrown);
        Assert.Equal(200, outcome.ActionStatusCode);
        Assert.Equal(1, outcome.ShelfRows);
        Assert.Equal(1, outcome.ShelfItemRows);
        Assert.Equal(
            [
                "NormalizeShelf",
                "NormalizeShelfItem",
                "ValidateShelfAsync",
                "ValidateShelfItemAsync",
                "OnBeforeSaveShelfAndReturnMainUIFormDTO",
                "OnBeforeShelfIsMapped",
                "OnBeforeShelfInsert",
                "OnBeforeSaveShelfItemAndReturnMainUIFormDTO",
                "OnAfterSaveShelfItemAndReturnMainUIFormDTO",
                "OnAfterSaveShelfAndReturnMainUIFormDTO",
            ],
            outcome.Log);
    }

    [Fact]
    public async Task A_body_the_generated_validators_refuse_never_reaches_Validate()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Too long", [], dryRun: false);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(["/shelfDTO/name"], ExceptionAnswer.FieldErrorKeys(body));
        Assert.Equal(["NormalizeShelf"], outcome.Log);
        Assert.Equal(0, outcome.ShelfRows);
    }

    [Fact]
    public async Task A_dry_run_of_a_valid_body_answers_204_commits_nothing_and_runs_no_write_hook()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["a1", "b2"], dryRun: true);

        Assert.Null(outcome.Thrown);
        Assert.Equal(StatusCodes.Status204NoContent, outcome.ActionStatusCode);
        Assert.Equal(0, outcome.ShelfRows);
        Assert.Equal(0, outcome.ShelfItemRows);
        Assert.Equal(
            ["NormalizeShelf", "NormalizeShelfItem", "NormalizeShelfItem", "ValidateShelfAsync", "ValidateShelfItemAsync", "ValidateShelfItemAsync"],
            outcome.Log);
    }

    [Fact]
    public async Task A_dry_run_of_a_body_Validate_refuses_answers_422_with_each_error_under_its_JSON_Pointer()
    {
        // "taken" is upper-cased by NormalizeShelfItem before ValidateShelfItemAsync refuses "TAKEN".
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Taken", ["a1", "taken"], dryRun: true);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal("validation_failed", body.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(["/orderedItemsSaveBodyDTO/1/shelfItemDTO/code", "/shelfDTO/name"], ExceptionAnswer.FieldErrorKeys(body));
        Assert.Equal(
            "Another item holds this code.",
            body.RootElement.GetProperty("fieldErrors").GetProperty("/orderedItemsSaveBodyDTO/1/shelfItemDTO/code")[0].GetString());
        Assert.Equal(0, outcome.ShelfRows);
        Assert.DoesNotContain(outcome.Log, x => x.StartsWith("OnBefore") || x.StartsWith("OnAfter"));
    }

    [Fact]
    public async Task A_generated_validator_error_of_a_nested_ordered_item_carries_its_pointer_key()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["a1", "b2", "toolong"], dryRun: true);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(["/orderedItemsSaveBodyDTO/2/shelfItemDTO/code"], ExceptionAnswer.FieldErrorKeys(body));
    }

    [Fact]
    public async Task A_generated_validator_error_of_an_ordered_item_s_own_ordered_item_carries_both_indexes()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["a1"], dryRun: true, firstItemTags: ["red", "toolong"]);

        (int status, JsonDocument body) = await ExceptionAnswer.HandleAsync(outcome.Thrown!);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(["/orderedItemsSaveBodyDTO/0/orderedTagsSaveBodyDTO/1/shelfItemTagDTO/label"], ExceptionAnswer.FieldErrorKeys(body));
    }

    [Fact]
    public async Task A_save_writes_an_ordered_item_s_own_ordered_items()
    {
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["a1"], dryRun: false, firstItemTags: ["red"]);

        Assert.Null(outcome.Thrown);
        Assert.Equal(1, outcome.ShelfItemRows);
    }

    [Fact]
    public async Task A_new_parent_s_items_are_not_refused_for_the_parent_key_the_write_stamps()
    {
        // A new Shelf has no id yet, so each item's required ShelfId is 0 until the write stamps it.
        GeneratedSaveRuntimeHarness.Outcome outcome = await GeneratedSaveRuntimeHarness.RunAsync("Oak", ["a1"], dryRun: true);

        Assert.Null(outcome.Thrown);
    }
}

