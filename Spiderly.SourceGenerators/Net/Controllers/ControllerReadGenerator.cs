using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the read actions of one entity's base controller: its list, Excel export, form and
    /// single-record actions, and the actions of its many-to-one, one-to-many and many-to-many properties.
    /// </summary>
    internal static class ControllerReadGenerator
    {
        internal static string GetReadMethods(SpiderlyClass controllerEntity, List<SpiderlyClass> allEntities, NullableContextOptions nullableContext)
        {
            string referencedProjectEntityClassIdType = controllerEntity.GetIdType(allEntities);
            string entityServiceField = $"_serviceProvider.GetRequiredService<{controllerEntity.Name}ServiceGenerated>()";
            string readPermissionAttribute = Helpers.GetAuthGuardAttribute(controllerEntity, CrudCodes.Read);

            return $$"""
        /// <summary>
        /// Returns a paginated list of {{controllerEntity.Name}} records.
        /// </summary>
        [HttpPost]
        {{readPermissionAttribute}}public virtual async Task<PaginatedResultDTO<{{controllerEntity.Name}}DTO>> GetPaginated{{controllerEntity.Name}}List(FilterDTO filterDTO)
        {
            return await {{entityServiceField}}.GetPaginated{{controllerEntity.Name}}List(filterDTO, _context.DbSet<{{controllerEntity.Name}}>());
        }

        /// <summary>
        /// Exports {{controllerEntity.Name}} records to an Excel file.
        /// </summary>
        [HttpPost]
        {{readPermissionAttribute}}public virtual async Task<IActionResult> Export{{controllerEntity.Name}}ListToExcel(FilterDTO filterDTO)
        {
            byte[] fileContent = await {{entityServiceField}}.Export{{controllerEntity.Name}}ListToExcel(filterDTO, _context.DbSet<{{controllerEntity.Name}}>());
            return File(
                fileContent,
                _serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Spiderly.Shared.ExcelOptions>>().Value.ExcelContentType,
                Uri.EscapeDataString($"{_localizer.GetExcelTranslation("{{controllerEntity.Name}}ExcelExportName", "{{controllerEntity.Name}}List")}.xlsx")
            );
        }

        /// <summary>
        /// Returns all {{controllerEntity.Name}} records (non-paginated).
        /// </summary>
        [HttpGet]
        {{readPermissionAttribute}}public virtual async Task<List<{{controllerEntity.Name}}DTO>> Get{{controllerEntity.Name}}List()
        {
            return await {{entityServiceField}}.Get{{controllerEntity.Name}}DTOList(_context.DbSet<{{controllerEntity.Name}}>());
        }

        /// <summary>
        /// Returns the full form data for a single {{controllerEntity.Name}}, including related entities.
        /// </summary>
        [HttpGet]
        {{readPermissionAttribute}}public virtual async Task<{{controllerEntity.Name}}MainUIFormDTO> Get{{controllerEntity.Name}}MainUIFormDTO({{referencedProjectEntityClassIdType}} id)
        {
            return await {{entityServiceField}}.Get{{controllerEntity.Name}}MainUIFormDTO(id);
        }

        /// <summary>
        /// Returns a single {{controllerEntity.Name}} by ID.
        /// </summary>
        [HttpGet]
        {{readPermissionAttribute}}public virtual async Task<{{controllerEntity.Name}}DTO> Get{{controllerEntity.Name}}({{referencedProjectEntityClassIdType}} id)
        {
            return await {{entityServiceField}}.Get{{controllerEntity.Name}}DTO(id);
        }

{{GetManyToOneReadMethods(controllerEntity, allEntities, nullableContext)}}

{{string.Join("\n\n", GetOrderedOneToManyControllerMethods(controllerEntity, allEntities))}}

{{string.Join("\n\n", GetManyToManyControllerMethods(controllerEntity, allEntities))}}

{{string.Join("\n\n", GetComplexManyToManyListControllerMethods(controllerEntity, allEntities))}}
""";
        }

        #region Many To One

        private static string GetManyToOneReadMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities, NullableContextOptions nullableContext)
        {
            StringBuilder sb = new();

            foreach (SpiderlyProperty property in entity.Properties)
            {
                if (property.ShouldGenerateAutocompleteControllerMethod())
                {
                    sb.Append($$"""
{{GetAutocompleteMethod(property, entity, allEntities, nullableContext)}}

""");
                }

                if (property.ShouldGenerateDropdownControllerMethod())
                {
                    sb.Append($$"""
{{GetDropdownMethod(property, entity, allEntities)}}

""");
                }
            }

            return sb.ToString();
        }

        private static string GetAutocompleteMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> allEntities, NullableContextOptions nullableContext)
        {
            SpiderlyClass manyToOneEntity = Helpers.GetEntityByPropertyType(property, allEntities);

            if (manyToOneEntity == null)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.ControllerPropertyTypeUnresolvable,
                    property.Location ?? entity.Location,
                    property.EntityName, property.Name, property.Type);
            }

            string manyToOneEntityIdType = manyToOneEntity.GetIdType(allEntities);
            string manyToOneDisplayName = ClassAnalyzer.GetDisplayNameProperty(manyToOneEntity);

            return $$"""
        /// <summary>
        /// Returns autocomplete options for {{property.Name}} on {{entity.Name}}.
        /// </summary>
        [HttpGet]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<List<NamebookDTO<{{manyToOneEntityIdType}}>>> Get{{property.Name}}AutocompleteListFor{{entity.Name}}(int limit, string{{nullableContext.NullableSuffix()}} filter)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Get{{property.Name}}AutocompleteListFor{{entity.Name}}(
                limit,
                filter,
                _context.DbSet<{{manyToOneEntity.Name}}>()
            );
        }
""";
        }

        private static string GetDropdownMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            SpiderlyClass manyToOneEntity = Helpers.GetEntityByPropertyType(property, allEntities);

            if (manyToOneEntity == null)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.ControllerPropertyTypeUnresolvable,
                    property.Location ?? entity.Location,
                    property.EntityName, property.Name, property.Type);
            }

            string manyToOneEntityIdType = manyToOneEntity.GetIdType(allEntities);
            string manyToOneDisplayName = ClassAnalyzer.GetDisplayNameProperty(manyToOneEntity);

            return $$"""
        /// <summary>
        /// Returns dropdown options for {{property.Name}} on {{entity.Name}}.
        /// </summary>
        [HttpGet]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<List<NamebookDTO<{{manyToOneEntityIdType}}>>> Get{{property.Name}}DropdownListFor{{entity.Name}}()
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Get{{property.Name}}DropdownListFor{{entity.Name}}(
                _context.DbSet<{{manyToOneEntity.Name}}>()
            );
        }
""";
        }

        #endregion

        #region Many To Many

        private static List<string> GetManyToManyControllerMethods(SpiderlyClass referencedProjectEntityClass, List<SpiderlyClass> referencedProjectEntities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in referencedProjectEntityClass.Properties)
            {
                if (property.IsMultiSelectControlType() ||
                    property.IsMultiAutocompleteControlType())
                {
                    result.Add(GetManyToManySelectedEntitiesControllerMethod(property, referencedProjectEntityClass, referencedProjectEntities));
                }
                else if (property.HasSimpleManyToManyTableLazyLoadAttribute())
                {
                    result.Add(GetSimpleManyToManyTableLazyLoadControllerMethod(property, referencedProjectEntityClass, referencedProjectEntities));
                }
                else if (property.HasComplexManyToManyReadonlyTableAttribute())
                {
                    result.Add(GetComplexManyToManyReadonlyTableControllerMethod(property, referencedProjectEntityClass, referencedProjectEntities));
                }
            }

            return result;
        }

        private static string GetSimpleManyToManyTableLazyLoadControllerMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);
            string extractedEntityIdType = extractedEntity.GetIdType(entities);

            return $$"""
        /// <summary>
        /// Returns a paginated list of {{property.Name}} for {{entity.Name}}.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        public virtual async Task<PaginatedResultDTO<{{extractedEntity.Name}}DTO>> GetPaginated{{property.Name}}ListFor{{entity.Name}}(FilterDTO filterDTO)
        {
            return await _serviceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>().GetPaginated{{extractedEntity.Name}}List(filterDTO, _context.DbSet<{{extractedEntity.Name}}>().OrderBy(x => x.Id));
        }

        /// <summary>
        /// Exports {{property.Name}} for {{entity.Name}} to an Excel file.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        public virtual async Task<IActionResult> Export{{property.Name}}ListToExcelFor{{entity.Name}}(FilterDTO filterDTO)
        {
            byte[] fileContent = await _serviceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>().Export{{extractedEntity.Name}}ListToExcel(filterDTO, _context.DbSet<{{extractedEntity.Name}}>());
            return File(
                fileContent,
                _serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Spiderly.Shared.ExcelOptions>>().Value.ExcelContentType,
                Uri.EscapeDataString($"{_localizer.GetExcelTranslation("{{extractedEntity.Name}}ExcelExportName", "{{extractedEntity.Name}}List")}.xlsx")
            );
        }

        /// <summary>
        /// Returns selected {{property.Name}} IDs for {{entity.Name}} with lazy loading support.
        /// </summary>
        [HttpPost]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<LazyLoadSelectedIdsResultDTO<{{extractedEntityIdType}}>> LazyLoadSelected{{property.Name}}IdsFor{{entity.Name}}(FilterDTO filterDTO)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().LazyLoadSelected{{property.Name}}IdsFor{{entity.Name}}(filterDTO, _context.DbSet<{{extractedEntity.Name}}>().OrderBy(x => x.Id));
        }
""";
        }

        private static string GetComplexManyToManyReadonlyTableControllerMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

            return $$"""
        /// <summary>
        /// Returns a paginated list of {{property.Name}} for {{entity.Name}}.
        /// </summary>
        [HttpPost]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<PaginatedResultDTO<{{extractedEntity.Name}}DTO>> GetPaginated{{property.Name}}ListFor{{entity.Name}}(FilterDTO filterDTO)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().GetPaginated{{property.Name}}ListFor{{entity.Name}}(filterDTO, _context.DbSet<{{extractedEntity.Name}}>());
        }

        /// <summary>
        /// Exports {{property.Name}} for {{entity.Name}} to an Excel file.
        /// </summary>
        [HttpPost]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<IActionResult> Export{{property.Name}}ListToExcelFor{{entity.Name}}(FilterDTO filterDTO)
        {
            byte[] fileContent = await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Export{{property.Name}}ListToExcelFor{{entity.Name}}(filterDTO, _context.DbSet<{{extractedEntity.Name}}>());
            return File(
                fileContent,
                _serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Spiderly.Shared.ExcelOptions>>().Value.ExcelContentType,
                Uri.EscapeDataString($"{_localizer.GetExcelTranslation("{{extractedEntity.Name}}ExcelExportName", "{{extractedEntity.Name}}List")}.xlsx")
            );
        }
""";
        }

        private static string GetManyToManySelectedEntitiesControllerMethod(SpiderlyProperty property, SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, entities);

            return $$"""
        /// <summary>
        /// Returns selected {{property.Name}} for {{entity.Name}}.
        /// </summary>
        [HttpGet]
        [AuthGuard]
        public virtual async Task<List<NamebookDTO<{{extractedEntity.GetIdType(entities)}}>>> Get{{property.Name}}NamebookListFor{{entity.Name}}({{entity.GetIdType(entities)}} id)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Get{{property.Name}}NamebookListFor{{entity.Name}}(id);
        }
""";
        }

        #endregion

        #region One To Many

        private static List<string> GetOrderedOneToManyControllerMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            List<SpiderlyProperty> uiOrderedOneToManyProperties = Helpers.GetUIOrderedOneToManyProperties(entity);

            foreach (SpiderlyProperty property in uiOrderedOneToManyProperties)
            {
                result.Add($$"""
        /// <summary>
        /// Returns ordered {{property.Name}} for {{entity.Name}}.
        /// </summary>
        [HttpGet]
        {{Helpers.GetAuthGuardAttribute(entity, CrudCodes.Read)}}public virtual async Task<List<{{Helpers.ExtractTypeFromGenericType(property.Type)}}MainUIFormDTO>> GetOrdered{{property.Name}}For{{entity.Name}}({{entity.GetIdType(entities)}} id)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().GetOrdered{{property.Name}}For{{entity.Name}}(id);
        }
""");
            }

            return result;
        }

        #endregion

        #region Complex Many To Many List

        private static List<string> GetComplexManyToManyListControllerMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetComplexManyToManyListProperties())
            {
                SpiderlyClass junctionEntity = allEntities.Single(x => x.Name == Helpers.ExtractTypeFromGenericType(property.Type));

                result.Add($$"""
        /// <summary>
        /// Returns default {{property.Name}} for {{entity.Name}}.
        /// </summary>
        [HttpGet]
        [AuthGuard]
        public virtual async Task<List<{{junctionEntity.Name}}DTO>> GetDefault{{property.Name}}For{{entity.Name}}()
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().GetDefault{{property.Name}}For{{entity.Name}}();
        }
""");
            }

            return result;
        }

        #endregion
    }
}
