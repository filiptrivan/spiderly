using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the many-to-many parts of the MainUIFormDTO save: the multi-control and lazy-load table
    /// updates, the lazy-load query hook, and the complex list's field errors, updates and results.
    /// </summary>
    internal static class ServiceManyToManySaveGenerator
    {
        internal static List<string> GetManyToManyMultiControlTypesUpdateMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.Properties
                .Where(x => x.HasExcludeServiceMethodsFromGenerationAttribute() == false)
            )
            {
                if (property.IsMultiSelectControlType())
                {
                    result.Add($$"""
                await Update{{property.Name}}For{{entity.Name}}(savedDTO.Id, saveBodyDTO.Selected{{property.Name}}Ids);
""");
                }
                if (property.IsMultiAutocompleteControlType())
                {
                    result.Add($$"""
                await Update{{property.Name}}For{{entity.Name}}(savedDTO.Id, saveBodyDTO.Selected{{property.Name}}NamebookDTOList.Select(x => x.Id).ToList());
""");
                }
            }

            return result;
        }

        internal static List<string> GetSimpleManyToManyTableLazyLoad(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.Properties
                .Where(x => x.HasSimpleManyToManyTableLazyLoadAttribute())
            )
            {
                SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

                result.Add($$"""
                var all{{property.Name}}Query = await GetAll{{property.Name}}QueryFor{{entity.Name}}(_deps.Context.DbSet<{{extractedEntity.Name}}>());
                var {{property.Name.FirstCharToLower()}}Service = _deps.ServiceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>();
                var {{property.Name.FirstCharToLower()}}PaginatedResult = await {{property.Name.FirstCharToLower()}}Service.GetPaginated{{extractedEntity.Name}}Result(saveBodyDTO.{{property.Name}}TableFilter, all{{property.Name}}Query);
                await Update{{property.Name}}WithLazyTableSelectionFor{{entity.Name}}({{property.Name.FirstCharToLower()}}PaginatedResult.Query, savedDTO.Id, saveBodyDTO);
""");

            }

            return result;
        }

        internal static List<string> GetSimpleManyToManyTableLazyLoadGetAllQueryHook(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.Properties
                .Where(x => x.HasSimpleManyToManyTableLazyLoadAttribute())
            )
            {
                SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

                result.Add($$"""
        /// <summary>
        /// Lifecycle hook to customize the query for lazy-loaded {{property.Name}} many-to-many relationship.
        /// Override this method to add filters, includes, or ordering to the base query.
        /// </summary>
        /// <param name="query">The base query for {{extractedEntity.Name}} entities</param>
        /// <returns>Modified query</returns>
        protected virtual async Task<IQueryable<{{extractedEntity.Name}}>> GetAll{{property.Name}}QueryFor{{entity.Name}}(IQueryable<{{extractedEntity.Name}}> query)
        {
            return query;
        }
""");
            }

            return result;
        }

        internal static List<string> GetComplexManyToManyListUpdateCalls(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                result.Add($$"""
                await Update{{property.Name}}For{{entity.Name}}(savedDTO.Id, saveBodyDTO.{{property.Name}});
""");
            }

            return result;
        }

        internal static List<string> GetComplexManyToManyListResultProperties(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                result.Add($$"""
                    {{property.Name}} = await Get{{property.Name}}For{{entity.Name}}(savedDTO.Id),
""");
            }

            return result;
        }

        internal static List<string> GetComplexManyToManyListFieldErrorsCalls(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                result.Add($$"""
            Add{{property.Name}}FieldErrorsFor{{entity.Name}}(saveBodyDTO.{{property.Name}}, JsonPointer.Child(pointer, nameof({{entity.Name}}SaveBodyDTO.{{property.Name}})), fieldErrors);
""");
            }

            return result;
        }
    }
}
