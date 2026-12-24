using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// The HTML attributes of one details control: its form control binding and the inputs and
    /// outputs its control type needs (upload, options, table, calendar and others).
    /// </summary>
    internal static class NgDetailsControlAttributes
    {
        internal static string GetControlAttributes(SpiderlyProperty property, SpiderlyClass entity, bool isFromOrderedOneToMany)
        {
            UIControlTypeCodes controlType = NgDetailsControlType.GetUIControlType(property);

            if (controlType == UIControlTypeCodes.Decimal)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [decimal]=\"true\" [maxFractionDigits]=\"{property.GetDecimalScale()}\"";
            }
            else if (controlType == UIControlTypeCodes.Calendar)
            {
                string control = $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\"";

                if (property.Type.IsDateOnly())
                    return $"{control} [dateOnly]=\"true\"";
                if (property.Type.IsTimeOnly())
                    return $"{control} [timeOnly]=\"true\"";
                return $"{control} [showTime]=\"showTimeOn{property.Name}For{entity.Name}\"";
            }
            else if (controlType == UIControlTypeCodes.CheckBox)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" (onChange)=\"on{property.Name}For{entity.Name}Change.next($event)\"";
            }
            else if (controlType == UIControlTypeCodes.File)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [fileData]=\"{GetMainDTOFormGroupForMainUIForm(entity, isFromOrderedOneToMany)}.controls.{property.Name.FirstCharToLower()}Data.getRawValue()\" {GetUploadNameHtmlAttribute(entity, isFromOrderedOneToMany)}(onFileSelected)=\"upload{property.Name}For{entity.Name}($event, {GetMainDTOFormGroupForMainUIForm(entity, isFromOrderedOneToMany)})\" [disabled]=\"!isAuthorizedForSave\" [isUrlFileData]=\"{property.IsPublicUrl().ToString().ToLower()}\" {GetImageDimensionsHtmlAttributes(property)} {GetAcceptedFileTypesHtmlAttribute(property)} {GetMaxFileSizeHtmlAttribute(property)} ";
            }
            else if (controlType == UIControlTypeCodes.Dropdown)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [options]=\"{property.Name.FirstCharToLower()}OptionsFor{entity.Name}\" (onChange)=\"on{property.Name}For{entity.Name}Change.next($event)\"";
            }
            else if (controlType == UIControlTypeCodes.Autocomplete)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [options]=\"{property.Name.FirstCharToLower()}OptionsFor{entity.Name}\" [displayName]=\"{GetMainDTOFormGroupForMainUIForm(entity, isFromOrderedOneToMany)}.controls.{property.Name.FirstCharToLower()}DisplayName.getRawValue()\" (onTextInput)=\"search{property.Name}For{entity.Name}($event)\" ";
            }
            else if (controlType == UIControlTypeCodes.MultiSelect)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany, isControlDirectlyOnParent: true)}\" [options]=\"{property.Name.FirstCharToLower()}OptionsFor{entity.Name}\" [label]=\"t('{property.Name}')\" ";
            }
            else if (controlType == UIControlTypeCodes.MultiAutocomplete)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany, isControlDirectlyOnParent: true)}\" [options]=\"{property.Name.FirstCharToLower()}OptionsFor{entity.Name}\" (onTextInput)=\"search{property.Name}For{entity.Name}($event)\" [label]=\"t('{property.Name}')\" ";
            }
            else if (property.HasSimpleManyToManyTableLazyLoadAttribute())
            {
                return $$"""

                            [tableTitle]="t('{{property.Name}}')"
                            [cols]="{{property.Name.FirstCharToLower()}}TableColsFor{{entity.Name}}"
                            [getPaginatedListObservableMethod]="getPaginated{{property.Name}}ListObservableMethodFor{{entity.Name}}"
                            [exportListToExcelObservableMethod]="export{{property.Name}}ListToExcelObservableMethodFor{{entity.Name}}"
                            [showAddButton]="false"
                            [readonly]="!isAuthorizedForSave"
                            selectionMode="multiple"
                            [newlySelectedItems]="newlySelected{{property.Name}}IdsFor{{entity.Name}}"
                            [unselectedItems]="unselected{{property.Name}}IdsFor{{entity.Name}}"
                            [rows]="5"
                            (onLazyLoad)="on{{property.Name}}LazyLoadFor{{entity.Name}}($event)"
                            [selectedLazyLoadObservableMethod]="selected{{property.Name}}LazyLoadMethodFor{{entity.Name}}"
                            (onIsAllSelectedChange)="areAll{{property.Name}}SelectedChangeFor{{entity.Name}}($event)"
""";
            }
            else if (property.HasComplexManyToManyReadonlyTableAttribute())
            {
                return $$"""

                            [tableTitle]="t('{{property.Name}}')"
                            [cols]="{{property.Name.FirstCharToLower()}}TableColsFor{{entity.Name}}"
                            [getPaginatedListObservableMethod]="getPaginated{{property.Name}}ListObservableMethodFor{{entity.Name}}"
                            [exportListToExcelObservableMethod]="export{{property.Name}}ListToExcelObservableMethodFor{{entity.Name}}"
                            [showAddButton]="false"
                            [readonly]="true"
""";
            }
            else if (controlType == UIControlTypeCodes.ColorPicker)
            {
                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [showInputTextField]=\"show{property.Name}TextFieldFor{entity.Name}\"";
            }
            else if (controlType == UIControlTypeCodes.Editor || controlType == UIControlTypeCodes.Markdown)
            {
                if (property.HasS3PublicStorageAttribute())
                {
                    // acceptedFileTypes drives the editor's file-picker accept attribute; the markdown
                    // control has no picker (paste-only uploads), so it gets no such binding.
                    string acceptedFileTypes = controlType == UIControlTypeCodes.Editor
                        ? GetAcceptedFileTypesHtmlAttribute(property)
                        : "";

                    return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\" [uploadImageMethod]=\"upload{property.Name}ImageFor{entity.Name}\" {GetUploadNameHtmlAttribute(entity, isFromOrderedOneToMany)}{acceptedFileTypes}";
                }

                return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\"";
            }

            return $"[control]=\"{GetControlHtmlAttributeValue(property, entity, isFromOrderedOneToMany)}\"";
        }

        private static string GetMainDTOFormGroupForMainUIForm(SpiderlyClass entity, bool isFromOrderedOneToMany, bool isControlDirectlyOnParent = false)
        {
            string formGroup;

            if (isFromOrderedOneToMany)
                formGroup = $"{entity.Name.FirstCharToLower()}FormGroup";
            else
                formGroup = $"this.parentFormGroup";

            if (isControlDirectlyOnParent)
                return formGroup;

            return $"{formGroup}.controls.{entity.Name.FirstCharToLower()}DTO";
        }

        /// <summary>
        /// The <c>[name]</c> binding of an upload control: the value of the form's display name, the entity's string
        /// property with <c>[DisplayName]</c>, which the upload sends to make the file's address readable. An entity
        /// whose display name is a path or no string gets no binding, and its uploads send no name.
        /// </summary>
        private static string GetUploadNameHtmlAttribute(SpiderlyClass entity, bool isFromOrderedOneToMany)
        {
            // The entity's display name, when it is one of its own string columns; a path through a related row, an id
            // or a number has no form control here to read.
            string displayName = ClassAnalyzer.GetDisplayNameProperty(entity);
            SpiderlyProperty? displayNameProperty = entity.Properties
                .SingleOrDefault(x => x.Name == displayName && x.Type.Name == "string");

            if (displayNameProperty == null)
                return "";

            return $"[name]=\"{GetMainDTOFormGroupForMainUIForm(entity, isFromOrderedOneToMany)}.controls.{displayNameProperty.Name.FirstCharToLower()}.getRawValue()\" ";
        }

        private static string GetControlHtmlAttributeValue(SpiderlyProperty property, SpiderlyClass entity, bool isFromOrderedOneToMany, bool isControlDirectlyOnParent = false)
        {
            return $"{GetMainDTOFormGroupForMainUIForm(entity, isFromOrderedOneToMany, isControlDirectlyOnParent)}.getControl('{NgDetailsControlType.GetFormControlName(property)}')";
        }

        private static string GetImageDimensionsHtmlAttributes(SpiderlyProperty property)
        {
            int imageWidth = property.GetImageWidth();
            int imageHeight = property.GetImageHeight();

            List<string> attributes = new();

            if (imageWidth > 0)
                attributes.Add($"[imageWidth]=\"{imageWidth}\"");
            if (imageHeight > 0)
                attributes.Add($"[imageHeight]=\"{imageHeight}\"");

            if (attributes.Count == 0)
                return "";

            return string.Join(" ", attributes);
        }

        private static string GetAcceptedFileTypesHtmlAttribute(SpiderlyProperty property)
        {
            List<string>? fileTypes = property.GetAcceptedFileTypes();

            if (fileTypes == null || fileTypes.Count == 0)
                return "";

            string arrayLiteral = "[" + string.Join(", ", fileTypes.Select(t => $"'{t}'")) + "]";
            return $"[acceptedFileTypes]=\"{arrayLiteral}\"";
        }

        private static string GetMaxFileSizeHtmlAttribute(SpiderlyProperty property)
        {
            int maxFileSize = property.GetMaxFileSize();

            if (maxFileSize <= 0)
                return "";

            return $"[maxFileSize]=\"{maxFileSize}\"";
        }
    }
}
