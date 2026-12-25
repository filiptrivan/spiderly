using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads a property's <c>[UIControlType]</c>, and the controller methods its control needs.
    /// </summary>
    public static class UIControlTypeExtensions
    {
        public static bool IsColorControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.ColorPicker.ToString());
        }

        public static bool IsMultiSelectControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.MultiSelect.ToString());
        }

        public static bool IsMultiAutocompleteControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.MultiAutocomplete.ToString());
        }

        public static bool IsDropdownControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.Dropdown.ToString());
        }

        public static bool IsAutocompleteControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.Autocomplete.ToString());
        }

        public static bool IsEditorControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.Editor.ToString());
        }

        public static bool IsMarkdownControlType(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIControlType" && x.Value == UIControlTypeCodes.Markdown.ToString());
        }

        public static bool ShouldGenerateDropdownControllerMethod(this SpiderlyProperty property)
        {
            return property.IsDropdownControlType() || property.IsMultiSelectControlType() || property.HasGenerateCommaSeparatedDisplayNameAttribute();
        }

        public static bool ShouldGenerateAutocompleteControllerMethod(this SpiderlyProperty property)
        {
            // Every FK-bearing reference nav (M2O + 1-1 dependent) gets the matching
            // Get{Nav}AutocompleteListFor{Entity} endpoint, unless its UIControlType is overridden.
            // (Enum-typed properties are excluded — IsForeignKeyReferenceNav() is false for them — since
            // they bind to a static client-side dropdown over the TS enum, no backend endpoint needed.)
            if (
                property.IsForeignKeyReferenceNav() &&
                property.Attributes.Any(x => x.Name == "UIControlType") == false
            )
            {
                return true;
            }

            return property.IsAutocompleteControlType() || property.IsMultiAutocompleteControlType();
        }
    }
}
