using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the plain save of an entity's generated service: Save{Entity}AndReturnDTO, Save{Entity},
    /// its authorization, its mapping hooks and the loads of its many-to-one navigations.
    /// <see cref="GetSavingData"/> is the entry point of all save members.
    /// </summary>
    internal static class ServiceSaveGenerator
    {
        internal static string? GetSavingData(SpiderlyClass entity, List<SpiderlyClass> entities, NullableContextOptions nullableContext)
        {
            if (entity.IsAbstract || entity.IsReadonlyObject())
                return null;

            string entityIdType = entity.GetIdType(entities);

            return $$"""
{{ServiceMainUIFormSaveGenerator.GetSaveAndReturnMainUIFormDTOData(entity, entities)}}

        /// <summary>
        /// Saves a {{entity.Name}} entity and returns the DTO with blob data populated.
        /// </summary>
        /// <param name="saveDTO">The DTO containing entity data to save</param>
        /// <param name="authorizeUpdate">Whether to perform authorization check for Update operation</param>
        /// <param name="authorizeInsert">Whether to perform authorization check for Insert operation</param>
        /// <returns>Saved {{entity.Name}}DTO with blob properties populated</returns>
        public async virtual Task<{{entity.Name}}DTO> Save{{entity.Name}}AndReturnDTO({{entity.Name}}DTO saveDTO, bool authorizeUpdate, bool authorizeInsert)
        {
            return await _deps.Context.WithTransactionAsync(async () =>
            {
                var poco = await Save{{entity.Name}}(saveDTO, authorizeUpdate, authorizeInsert);

                var dto = poco.Adapt<{{entity.Name}}DTO>(Mapper.{{entity.Name}}ToDTOConfig());

{{ServiceReadGenerator.GetPopulateDTOWithBlobPartsForDTO(entity.Properties)}}

                return dto;
            });
        }

        /// <summary>
        /// Core save method that handles both insert and update operations for {{entity.Name}}.
        /// Validates the DTO, maps to entity, handles many-to-one relationships, and manages blob deletion.
        /// </summary>
        /// <param name="dto">The DTO containing entity data to save</param>
        /// <param name="authorizeUpdate">Whether to perform authorization check for Update operation</param>
        /// <param name="authorizeInsert">Whether to perform authorization check for Insert operation</param>
        /// <returns>Saved {{entity.Name}} entity</returns>
        public async virtual Task<{{entity.Name}}> Save{{entity.Name}}({{entity.Name}}DTO dto, bool authorizeUpdate, bool authorizeInsert)
        {
            {{entity.Name}}DTOValidationRules validationRules = new {{entity.Name}}DTOValidationRules();
            validationRules.ValidateAndThrow(dto);

            {{entity.Name}} poco = null!;
            await _deps.Context.WithTransactionAsync(async () =>
            {
                await OnBefore{{entity.Name}}IsMapped(dto);
                DbSet<{{entity.Name}}> dbSet = _deps.Context.DbSet<{{entity.Name}}>();

                await Authorize{{entity.Name}}SaveAsync(dto, authorizeUpdate, authorizeInsert);

{{ServiceBlobSaveGenerator.GetCurrentAddressDeclarations(entity, nullableContext)}}                if (dto.Id > 0)
                {
                    poco = await GetInstanceAsync<{{entity.Name}}, {{entityIdType}}>(dto.Id, dto.Version);
{{ServiceBlobSaveGenerator.GetUpdateFileChecks(entity)}}                    await OnBefore{{entity.Name}}Update(poco, dto);
                    dto.Adapt(poco, Mapper.{{entity.Name}}DTOToEntityConfig());
                    dbSet.Update(poco);
                }
                else
                {
{{ServiceBlobSaveGenerator.GetInsertFileChecks(entity)}}                    poco = dto.Adapt<{{entity.Name}}>(Mapper.{{entity.Name}}DTOToEntityConfig());
                    await OnBefore{{entity.Name}}Insert(poco, dto);
                    await dbSet.AddAsync(poco);
                }

{{string.Join("\n", GetManyToOneInstancesForSave(entity, entities))}}

                await _deps.Context.SaveChangesAsync();

{{string.Join("\n", ServiceBlobSaveGenerator.GetWrittenFileSteps(entity))}}

{{string.Join("\n", ServiceBlobSaveGenerator.GetEditorWrittenSteps(entity))}}
            });

            return poco;
        }{{ServiceBlobSaveGenerator.GetCheckFileAddressesMethod(entity, nullableContext)}}

        private async Task Authorize{{entity.Name}}SaveAsync({{entity.Name}}DTO dto, bool authorizeUpdate, bool authorizeInsert)
        {
            if (dto.Id > 0)
            {
                if (authorizeUpdate)
                {
                    {{ServicesGenerator.GetAuthorizeEntityMethodCall(entity.Name, CrudCodes.Update, "dto")}}
                }
            }
            else
            {
                if (authorizeInsert)
                {
                    {{ServicesGenerator.GetAuthorizeEntityMethodCall(entity.Name, CrudCodes.Insert, "dto")}}
                }
            }
        }

        /// <summary>
        /// Lifecycle hook called before the {{entity.Name}}DTO is mapped to the entity. It is part of the
        /// write. Put a refusal in Validate{{entity.Name}}Async and a change of the body in
        /// Normalize{{entity.Name}}, so a dry run sees both.
        /// This method runs inside a database transaction.
        /// </summary>
        /// <param name="{{entity.Name.FirstCharToLower()}}DTO">The DTO about to be mapped</param>
        protected virtual Task OnBefore{{entity.Name}}IsMapped({{entity.Name}}DTO {{entity.Name.FirstCharToLower()}}DTO) => Task.CompletedTask;

        /// <summary>
        /// Lifecycle hook called before updating an existing {{entity.Name}} entity. It is part of the
        /// write. Put a refusal in Validate{{entity.Name}}Async, so a dry run sees it.
        /// This method runs inside a database transaction.
        /// </summary>
        /// <param name="{{entity.Name.FirstCharToLower()}}">The existing entity being updated</param>
        /// <param name="{{entity.Name.FirstCharToLower()}}DTO">The DTO containing new data</param>
        protected virtual Task OnBefore{{entity.Name}}Update({{entity.Name}} {{entity.Name.FirstCharToLower()}}, {{entity.Name}}DTO {{entity.Name.FirstCharToLower()}}DTO) => Task.CompletedTask;

        /// <summary>
        /// Lifecycle hook called before inserting a new {{entity.Name}} entity. It is part of the
        /// write. Put a refusal in Validate{{entity.Name}}Async, so a dry run sees it.
        /// This method runs inside a database transaction.
        /// </summary>
        /// <param name="{{entity.Name.FirstCharToLower()}}">The new entity being inserted</param>
        /// <param name="{{entity.Name.FirstCharToLower()}}DTO">The DTO containing the data</param>
        protected virtual Task OnBefore{{entity.Name}}Insert({{entity.Name}} {{entity.Name.FirstCharToLower()}}, {{entity.Name}}DTO {{entity.Name.FirstCharToLower()}}DTO) => Task.CompletedTask;
""";
        }

        /// <summary>
        /// Emits one <c>FindAsync</c> + navigation-attach block per M2O relationship.
        ///
        /// This is intentionally not optimized into a direct scalar-FK assignment, even when the
        /// entity declares an explicit FK property. Two reasons to keep the load:
        ///   1. <c>Save{Entity}AndReturnDTO</c> maps the saved entity back through
        ///      <c>{Entity}ToDTOConfig</c>, which reads <c>src.Nav.{DisplayName}</c> to populate
        ///      <c>{Nav}DisplayName</c> fields on the response DTO. Skipping the load leaves those
        ///      fields null — the admin grids and autocomplete chips would render empty.
        ///   2. The generated CRUD path is an admin-panel path. Volume is low and latency is not
        ///      user-facing, so the readability of "load parent, assign nav" wins over shaving a
        ///      roundtrip. Hot paths (storefront order placement, bulk sync) are hand-written —
        ///      those can assign the explicit FK scalar directly and skip this detour.
        ///
        /// If you ever need to change this, also rework <c>Save{Entity}AndReturnDTO</c> to do a
        /// single post-save <c>Include</c>-query for the navs referenced by DisplayName mappings.
        /// </summary>
        private static List<string> GetManyToOneInstancesForSave(SpiderlyClass entityClass, List<SpiderlyClass> allEntityClasses)
        {
            List<string> result = new();

            // Hydrate each FK-bearing reference nav (M2O + 1-1 dependent) from dto.{Nav}Id. Critical for a
            // shadow-FK 1-1 dependent (no {Nav}Id scalar) — otherwise the FK is dropped on insert/update.
            // A server-owned nav is left as it is: stored on an update, and as OnBefore{Entity}Insert set it on an insert.
            List<SpiderlyProperty> properties = entityClass.Properties
                .Where(prop => prop.IsForeignKeyReferenceNav() && prop.IsServerOwned(entityClass) == false)
                .ToList();

            foreach (SpiderlyProperty prop in properties)
            {
                SpiderlyClass? classOfManyToOneProperty = GetClassOfManyToOneProperty(prop.Type.Name, allEntityClasses);

                if (classOfManyToOneProperty == null)
                    continue;

                // The guard and the access expression MUST read the same DTO property, so both go through
                // ResolveDTOForeignKeyName. Deriving them separately is what emitted a reference to a
                // non-existent member for a [ForeignKey]-renamed scalar (CS1061).
                string dtoForeignKeyName = prop.ResolveDTOForeignKeyName(entityClass);
                string idType = classOfManyToOneProperty.GetIdType(allEntityClasses);

                // A BusinessObject is version-checked elsewhere in the save, so its lookup passes an explicit
                // null version; a ReadonlyObject has no version to check. That argument is the ONLY difference
                // between the two shapes — they were two copies of this block until one was edited alone.
                string versionArgument =
                    classOfManyToOneProperty.IsBusinessObject() || classOfManyToOneProperty.IsReadonlyObject() == false
                        ? ", null"
                        : "";

                result.Add($$"""
                if (dto.{{dtoForeignKeyName}} > 0)
                {
                    poco.{{prop.Name}} = await GetInstanceAsync<{{prop.Type.Name}}, {{idType}}>({{prop.GetDTOForeignKeyAccessExpression(entityClass, idType, "dto")}}{{versionArgument}});
                }
                else
                {
                    var _ = poco.{{prop.Name}}; // HACK
                    poco.{{prop.Name}} = null!;
                }
""");
            }

            return result;
        }

        private static SpiderlyClass? GetClassOfManyToOneProperty(string propType, List<SpiderlyClass> allEntityClasses)
        {
            SpiderlyClass? manyToOneclass = allEntityClasses.SingleOrDefault(x => x.Name == propType);

            if (manyToOneclass == null)
                return null;

            return manyToOneclass;
        }
    }
}
