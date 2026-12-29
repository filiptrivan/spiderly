using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// The CRUD methods the generated Angular <c>ApiGeneratedService</c> holds for one <c>[SpiderlyEntity]</c>:
    /// table data, export, get, autocomplete and dropdown lists, many-to-many, save, upload and delete.
    /// A name in <c>alreadyAddedMethods</c> (a hand-written controller method) is skipped.
    /// </summary>
    internal static class NgEntityCrudMethodsGenerator
    {
        internal static string Write(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsManyToMany())
                return null!; // Consumed via result.Add(...) in GetAngularHttpMethods, then string.Join'd — null is swallowed as "".

            return $$"""
{{GetBaseTableDataAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseExportListToExcelAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetListAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetMainUIFormAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetAngularControllerMethod(entity, alreadyAddedMethods)}}

{{GetBaseGetListForAutocompleteAngularControllerMethods(entity, alreadyAddedMethods)}}

{{GetBaseGetListForDropdownAngularControllerMethods(entity, alreadyAddedMethods)}}

{{string.Join("\n\n", GetBaseOrderedOneToManyAngularControllerMethods(entity, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseManyToManyAngularControllerMethods(entity, allEntities, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseComplexManyToManyListAngularControllerMethods(entity, allEntities, alreadyAddedMethods))}}

{{GetBaseSaveAngularControllerMethod(entity, alreadyAddedMethods)}}

{{string.Join("\n\n", GetBaseUploadBlobAngularControllerMethods(entity, alreadyAddedMethods))}}

{{string.Join("\n\n", GetBaseUploadEditorImageAngularControllerMethods(entity, alreadyAddedMethods))}}

{{GetBaseDeleteAngularControllerMethods(entity, alreadyAddedMethods)}}

{{GetBaseDeleteListAngularControllerMethods(entity, alreadyAddedMethods)}}

""";
        }

        #region Ordered One To Many

        private static List<string> GetBaseOrderedOneToManyAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> uiOrderedOneToManyProperties = Helpers.GetUIOrderedOneToManyProperties(entity);

            foreach (SpiderlyProperty property in uiOrderedOneToManyProperties)
            {
                result.Add(GetBaseOrderedOneToManyAngularControllerMethod(property, entity, alreadyAddedMethods));
            }

            return result;
        }

        private static string GetBaseOrderedOneToManyAngularControllerMethod(SpiderlyProperty uiOrderedOneToManyProperty, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetOrdered{uiOrderedOneToManyProperty.Name}For{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> getAndDeleteParameter = new Dictionary<string, string> { { "id", "number" } };

            return NgApiMethodGenerator.Write(
                methodName, getAndDeleteParameter, $"{Helpers.ExtractTypeFromGenericType(uiOrderedOneToManyProperty.Type)}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase
            );
        }

        #endregion

        #region Many To Many

        private static List<string> GetBaseManyToManyAngularControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.IsMultiSelectControlType() ||
                    property.IsMultiAutocompleteControlType())
                {
                    result.Add(GetBaseManyToManyMultiControlTypesAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
                else if (property.HasSimpleManyToManyTableLazyLoadAttribute())
                {
                    result.Add(GetBaseManyToManyTableDataAngularControllerMethod(property, entity, allEntities, alreadyAddedMethods));
                    result.Add(GetBaseManyToManyTableDataExportAngularControllerMethod(property, entity, alreadyAddedMethods));
                    result.Add(GetBaseSimpleManyToManyTableLazyLoadAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
                else if (property.HasComplexManyToManyReadonlyTableAttribute())
                {
                    result.Add(GetBaseManyToManyTableDataAngularControllerMethod(property, entity, allEntities, alreadyAddedMethods));
                    result.Add(GetBaseManyToManyTableDataExportAngularControllerMethod(property, entity, alreadyAddedMethods));
                }
            }

            return result;
        }

        #region Simple Many To Many Table Lazy Load

        private static string GetBaseSimpleManyToManyTableLazyLoadAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"LazyLoadSelected{property.Name}IdsFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, "LazyLoadSelectedIdsResult", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }

        private static string GetBaseManyToManyTableDataAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> entities, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetPaginated{property.Name}ListFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, $"PaginatedResult<{extractedEntity.Name}>", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }

        private static string GetBaseManyToManyTableDataExportAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Export{property.Name}ListToExcelFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBlob);
        }

        #endregion

        #region Multi Control Types

        private static string GetBaseManyToManyMultiControlTypesAngularControllerMethod(SpiderlyProperty property, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{property.Name}NamebookListFor{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> getAndDeleteParameter = new Dictionary<string, string> { { "id", "number" } };

            return NgApiMethodGenerator.Write(
                methodName, getAndDeleteParameter, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner
            );
        }

        #endregion

        #endregion

        #region Complex Many To Many List

        private static List<string> GetBaseComplexManyToManyListAngularControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                SpiderlyClass junctionEntity = allEntities.Single(x => x.Name == Helpers.ExtractTypeFromGenericType(property.Type));

                string methodName = $"GetDefault{property.Name}For{entity.Name}";

                if (alreadyAddedMethods.Contains(methodName))
                    continue;

                result.Add(NgApiMethodGenerator.Write(
                    methodName, null, $"{junctionEntity.Name}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner
                ));
            }

            return result;
        }

        #endregion

        private static string? GetBaseDeleteAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Delete{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new Dictionary<string, string> { { "id", "number" } };

            return NgApiMethodGenerator.Write(methodName, getAndDeleteParameters, "any", HttpTypeCodes.Delete, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseDeleteListAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Delete{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "ids", "number[]" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static List<string> GetBaseUploadBlobAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                result.Add(GetBaseUploadBlobAngularControllerMethod(property, entity, alreadyAddedMethods));
            }

            return result;
        }

        private static string GetBaseUploadBlobAngularControllerMethod(SpiderlyProperty blobProperty, SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Upload{blobProperty.Name}For{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null!; // Consumed via result.Add(...), then string.Join'd — null is swallowed as "".

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "file", "FormData" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, "UploadedFile", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static List<string> GetBaseUploadEditorImageAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                string methodName = $"Upload{property.Name}ImageFor{entity.Name}";

                if (alreadyAddedMethods.Contains(methodName))
                    continue;

                Dictionary<string, string> postParameter = new Dictionary<string, string> { { "file", "FormData" } };

                result.Add(NgApiMethodGenerator.Write(methodName, postParameter, "UploadedFile", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBase));
            }

            return result;
        }

        private static string? GetBaseSaveAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            if (entity.IsReadonlyObject())
                return null;

            string methodName = $"Save{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            // The server answers a valid dry run with 204, which HttpClient gives as null.
            string answer = $"{entity.Name}MainUIForm | null";

            return $$"""
    {{methodName.FirstCharToLower()}} = (saveBodyDTO: {{entity.Name}}SaveBody, dryRun = false): Observable<{{answer}}> => {
        const params = dryRun ? '?dryRun=true' : '';
        return this.http.put<{{answer}}>(`${this.config.apiUrl}/{{entity.ControllerName}}/{{methodName}}${params}`, saveBodyDTO{{Settings.HttpOptionsBase}});
    }
""";
        }

        private static string GetBaseGetListForAutocompleteAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            StringBuilder sb = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.ShouldGenerateAutocompleteControllerMethod())
                {
                    string methodName = $"Get{property.Name}AutocompleteListFor{entity.Name}";

                    if (alreadyAddedMethods.Contains(methodName))
                        continue;

                    Dictionary<string, string> getAndDeleteParameters = new()
                    {
                        { "limit", "number" },
                        { "filter", "string" },
                    };

                    sb.AppendLine(NgApiMethodGenerator.Write(methodName, getAndDeleteParameters, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner));
                }
            }

            return sb.ToString();
        }

        private static string GetBaseGetListForDropdownAngularControllerMethods(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            StringBuilder sb = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.ShouldGenerateDropdownControllerMethod())
                {
                    string methodName = $"Get{property.Name}DropdownListFor{entity.Name}";

                    if (alreadyAddedMethods.Contains(methodName))
                        continue;

                    Dictionary<string, string> getAndDeleteParameters = new();

                    sb.AppendLine(NgApiMethodGenerator.Write(methodName, getAndDeleteParameters, "Namebook[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsSkipSpinner));
                }
            }

            return sb.ToString();
        }

        private static string? GetBaseGetMainUIFormAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}MainUIFormDTO";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new() { { "id", "number" } };

            return NgApiMethodGenerator.Write(methodName, getAndDeleteParameters, returnType: $"{entity.Name}MainUIForm", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseGetAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> getAndDeleteParameters = new() { { "id", "number" } };

            return NgApiMethodGenerator.Write(methodName, getAndDeleteParameters, $"{entity.Name}", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseGetListAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Get{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            return NgApiMethodGenerator.Write(methodName, null, $"{entity.Name}[]", HttpTypeCodes.Get, entity.ControllerName!, Settings.HttpOptionsBase);
        }

        private static string? GetBaseExportListToExcelAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"Export{entity.Name}ListToExcel";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, "any", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsBlob);
        }

        private static string? GetBaseTableDataAngularControllerMethod(SpiderlyClass entity, HashSet<string> alreadyAddedMethods)
        {
            string methodName = $"GetPaginated{entity.Name}List";

            if (alreadyAddedMethods.Contains(methodName))
                return null;

            Dictionary<string, string> postAndPutParameter = new Dictionary<string, string> { { "filterDTO", "Filter" } };

            return NgApiMethodGenerator.Write(methodName, postAndPutParameter, $"PaginatedResult<{entity.Name}>", HttpTypeCodes.Post, entity.ControllerName!, Settings.HttpOptionsSkipSpinner);
        }
    }
}
