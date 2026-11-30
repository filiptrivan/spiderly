using FluentValidation.Results;
using Spiderly.Shared.Exceptions;

namespace Spiderly.Shared.Tests;

/// <summary>
/// A field error's key is a JSON Pointer into the request body (RFC 6901), so a client puts each message on
/// its field without parsing the key.
/// </summary>
public class FieldErrorsTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Name", "/name")]
    [InlineData("ShelfDTO.Name", "/shelfDTO/name")]
    [InlineData("OrderedItemsSaveBodyDTO[2].ItemDTO.Code", "/orderedItemsSaveBodyDTO/2/itemDTO/code")]
    [InlineData("Grid[1][3]", "/grid/1/3")]
    [InlineData("SKU", "/sku")]
    public void A_FluentValidation_property_path_becomes_a_pointer_as_the_request_body_names_it(string propertyPath, string pointer)
    {
        Assert.Equal(pointer, JsonPointer.FromPropertyPath(propertyPath));
    }

    [Fact]
    public void A_pointer_segment_escapes_tilde_and_slash()
    {
        Assert.Equal("/tags/a~1b~0c", JsonPointer.Child("/tags", "a/b~c"));
    }

    [Fact]
    public void A_nested_body_s_errors_sit_under_its_pointer()
    {
        FieldErrors item = new();
        item.Add("/itemDTO/code", "Taken.");

        FieldErrors body = new();
        body.Add(JsonPointer.Child(JsonPointer.Child("", "OrderedItemsSaveBodyDTO"), 2), item);
        body.Add("/shelfDTO", new ValidationResult([new ValidationFailure("Name", "Too long.")]));

        Assert.Equal(
            new Dictionary<string, string[]>
            {
                ["/orderedItemsSaveBodyDTO/2/itemDTO/code"] = ["Taken."],
                ["/shelfDTO/name"] = ["Too long."],
            },
            body.ToDictionary());
    }

    [Fact]
    public void ThrowIfAny_throws_only_when_an_error_is_held()
    {
        FieldErrors fieldErrors = new();
        fieldErrors.ThrowIfAny();

        fieldErrors.Add("/name", "Required.");

        SpiderlyValidationException thrown = Assert.Throws<SpiderlyValidationException>(fieldErrors.ThrowIfAny);
        Assert.Equal(["Required."], thrown.Errors["/name"]);
    }
}
