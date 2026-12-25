using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// Which control a details property renders as, and the facts that follow from that control:
    /// its selector, its form control name and its width in the grid.
    /// </summary>
    internal static class NgDetailsControlType
    {
        internal static UIControlTypeCodes GetUIControlType(SpiderlyProperty property)
        {
            SpiderlyAttribute uiControlTypeAttribute = property.Attributes.SingleOrDefault(x => x.Name == "UIControlType");

            if (uiControlTypeAttribute != null)
            {
                Enum.TryParse(uiControlTypeAttribute.Value, out UIControlTypeCodes parseResult);
                return parseResult;
            }

            if (property.IsBlob())
                return UIControlTypeCodes.File;

            // Enum-typed entity properties render as a dropdown bound to the TS enum (no API round-trip).
            // Must come before the M2O check because IsEnum short-circuits IsManyToOneType for the same property.
            if (property.IsEnum)
                return UIControlTypeCodes.Dropdown;

            // FK-bearing reference navs (M2O + 1-1 dependent) render as the reference autocomplete.
            if (property.IsForeignKeyReferenceNav())
                return UIControlTypeCodes.Autocomplete;

            if (property.HasSimpleManyToManyTableLazyLoadAttribute())
                return UIControlTypeCodes.Table;

            if (property.HasComplexManyToManyReadonlyTableAttribute())
                return UIControlTypeCodes.Table;

            switch (property.Type.ScalarKind)
            {
                case SpiderlyScalarKind.String:
                    return UIControlTypeCodes.TextBox;
                case SpiderlyScalarKind.Boolean:
                    return UIControlTypeCodes.CheckBox;
                case SpiderlyScalarKind.DateTime:
                case SpiderlyScalarKind.DateOnly:
                case SpiderlyScalarKind.TimeOnly:
                    return UIControlTypeCodes.Calendar;
                case SpiderlyScalarKind.Decimal:
                    return UIControlTypeCodes.Decimal;
                case SpiderlyScalarKind.Integer:
                    return UIControlTypeCodes.Integer;
                default:
                    break;
            }

            return UIControlTypeCodes.None; // Note: We can't throw exception here
        }

        /// <summary>
        /// The selector of the control that renders <paramref name="controlType"/>.
        /// The switch has no discard arm, and CS8509 is an error in this project.
        /// So a new <see cref="UIControlTypeCodes"/> value fails the compile until it gets a selector here.
        /// A new control can also need its attributes (<see cref="NgDetailsControlAttributes.GetControlAttributes"/>), its width
        /// (<see cref="GetUIControlWidth"/>) and its place in the order (<see cref="NgDetailsProperties.GetOrderedPropertiesForUIBlocks"/>).
        /// </summary>
        internal static string GetUIStringControlType(UIControlTypeCodes controlType) => controlType switch
        {
            UIControlTypeCodes.Autocomplete => "spiderly-autocomplete",
            UIControlTypeCodes.Calendar => "spiderly-calendar",
            UIControlTypeCodes.CheckBox => "spiderly-checkbox",
            UIControlTypeCodes.ColorPicker => "spiderly-colorpicker",
            UIControlTypeCodes.Dropdown => "spiderly-dropdown",
            UIControlTypeCodes.Editor => "spiderly-editor",
            UIControlTypeCodes.Markdown => "spiderly-markdown",
            UIControlTypeCodes.File => "spiderly-file",
            UIControlTypeCodes.MultiAutocomplete => "spiderly-multiautocomplete",
            UIControlTypeCodes.MultiSelect => "spiderly-multiselect",
            UIControlTypeCodes.Integer or UIControlTypeCodes.Decimal => "spiderly-number",
            UIControlTypeCodes.Password => "spiderly-password",
            UIControlTypeCodes.TextArea => "spiderly-textarea",
            UIControlTypeCodes.TextBox => "spiderly-textbox",
            UIControlTypeCodes.Table => "spiderly-data-table",
            UIControlTypeCodes.None => $"Unknown UIControlType: '{controlType}'.",
        };

        internal static string? GetFormControlName(SpiderlyProperty property)
        {
            // Enum-typed properties bind directly to the property name (the DTO field is the enum value, not a synthesized FK).
            if (property.IsEnum)
                return property.Name.FirstCharToLower();

            // FK-bearing reference navs bind to the flattened {Nav}Id the DTO carries, not the raw nav name.
            if (property.IsForeignKeyReferenceNav())
                return $"{property.Name.FirstCharToLower()}Id";

            if (property.IsMultiSelectControlType())
                return $"selected{property.Name}Ids";

            if (property.IsMultiAutocompleteControlType())
                return $"selected{property.Name}NamebookDTOList";

            return property.Name.FirstCharToLower();
        }

        internal static string? GetUIControlWidth(SpiderlyProperty property, bool isFromOrderedOneToMany)
        {
            SpiderlyAttribute uiControlWidthAttribute = property.Attributes.SingleOrDefault(x => x.Name == "UIControlWidth");

            if (uiControlWidthAttribute != null)
                return uiControlWidthAttribute.Value;

            UIControlTypeCodes controlType = GetUIControlType(property);

            if (controlType == UIControlTypeCodes.File ||
                controlType == UIControlTypeCodes.TextArea ||
                controlType == UIControlTypeCodes.MultiSelect ||
                controlType == UIControlTypeCodes.MultiAutocomplete ||
                controlType == UIControlTypeCodes.Table ||
                controlType == UIControlTypeCodes.Editor ||
                controlType == UIControlTypeCodes.Markdown)
            {
                return "col-8";
            }

            if (isFromOrderedOneToMany)
                return "col-8";

            return "col-8 md:col-4";
        }
    }
}
