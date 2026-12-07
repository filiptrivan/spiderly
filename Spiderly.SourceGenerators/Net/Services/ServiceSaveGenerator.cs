using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    internal static class ServiceSaveGenerator
    {
        internal static string? GetSavingData(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            if (entity.IsAbstract || entity.IsReadonlyObject())
                return null;

            string entityIdType = entity.GetIdType(entities);

            return $$"""
{{GetSaveAndReturnMainUIFormDTOData(entity, entities)}}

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

                if (dto.Id > 0)
                {
                    poco = await GetInstanceAsync<{{entity.Name}}, {{entityIdType}}>(dto.Id, dto.Version);
                    await OnBefore{{entity.Name}}Update(poco, dto);
                    dto.Adapt(poco, Mapper.{{entity.Name}}DTOToEntityConfig());
                    dbSet.Update(poco);
                }
                else
                {
                    poco = dto.Adapt<{{entity.Name}}>(Mapper.{{entity.Name}}DTOToEntityConfig());
                    await OnBefore{{entity.Name}}Insert(poco, dto);
                    await dbSet.AddAsync(poco);
                }

{{string.Join("\n", GetManyToOneInstancesForSave(entity, entities))}}

                await _deps.Context.SaveChangesAsync();

{{string.Join("\n", GetMoveStagedBlobMethods(entity))}}

{{string.Join("\n", GetNonActiveDeleteBlobMethods(entity))}}

{{string.Join("\n", GetNonActiveDeleteEditorImageMethods(entity))}}
            });

            return poco;
        }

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

        private static string GetSaveAndReturnMainUIFormDTOData(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            string saveBodyPointerExample = $"/{entity.Name.FirstCharToLower()}DTO/name";

            return $$"""
        /// <summary>
        /// Saves a {{entity.Name}} and returns the MainUIFormDTO with all related collections. It authorizes
        /// first. Then it runs NormalizeAndValidate{{entity.Name}}SaveBodyAsync, and then
        /// Write{{entity.Name}}AndReturnMainUIFormDTO.
        /// </summary>
        /// <param name="saveBodyDTO">The SaveBodyDTO containing entity data and related selections</param>
        /// <param name="authorizeUpdate">Whether to perform authorization check for Update operation</param>
        /// <param name="authorizeInsert">Whether to perform authorization check for Insert operation</param>
        /// <returns>{{entity.Name}}MainUIFormDTO with saved data and updated collections</returns>
        public virtual async Task<{{entity.Name}}MainUIFormDTO> Save{{entity.Name}}AndReturnMainUIFormDTO({{entity.Name}}SaveBodyDTO saveBodyDTO, bool authorizeUpdate, bool authorizeInsert)
        {
            // A body with no {{entity.Name}}DTO reads nothing: the generated validators refuse it.
            if (saveBodyDTO.{{entity.Name}}DTO != null)
                await Authorize{{entity.Name}}SaveAsync(saveBodyDTO.{{entity.Name}}DTO, authorizeUpdate, authorizeInsert);

            await NormalizeAndValidate{{entity.Name}}SaveBodyAsync(saveBodyDTO);

            // A unique violation of the write answers as the validators do, checked again in a new scope.
            return await UniqueViolation.WriteAsync(
                () => Write{{entity.Name}}AndReturnMainUIFormDTO(saveBodyDTO),
                scoped => scoped.GetRequiredService<{{entity.Name}}ServiceGenerated>().NormalizeAndValidate{{entity.Name}}SaveBodyAsync(saveBodyDTO),
                _deps.ServiceProvider,
                _deps.Localizer);
        }

        /// <summary>
        /// A dry run of Save{{entity.Name}}AndReturnMainUIFormDTO. It authorizes, normalizes and validates as
        /// the save does, and then it stops. It opens no transaction and runs no write hook. A refusal
        /// throws the same 422 that the save throws.
        /// </summary>
        /// <example>
        /// await productService.DryRunSaveProductAsync(saveBodyDTO, authorizeUpdate: true, authorizeInsert: true);
        /// </example>
        public virtual async Task DryRunSave{{entity.Name}}Async({{entity.Name}}SaveBodyDTO saveBodyDTO, bool authorizeUpdate, bool authorizeInsert)
        {
            if (saveBodyDTO.{{entity.Name}}DTO != null)
                await Authorize{{entity.Name}}SaveAsync(saveBodyDTO.{{entity.Name}}DTO, authorizeUpdate, authorizeInsert);

            await NormalizeAndValidate{{entity.Name}}SaveBodyAsync(saveBodyDTO);
        }

        /// <summary>
        /// The Normalize and Validate steps of a save. It writes nothing. Normalize runs first, then the
        /// generated validators, then Validate{{entity.Name}}Async. Validate runs only on a body that the
        /// generated validators pass. A refusal throws a SpiderlyValidationException (a 422). Each error
        /// is under its JSON Pointer into <paramref name="saveBodyDTO"/>.
        /// </summary>
        /// <example>
        /// A custom save endpoint runs the same steps: authorize, then
        /// await NormalizeAndValidateProductSaveBodyAsync(saveBodyDTO), then its own write.
        /// </example>
        public virtual async Task NormalizeAndValidate{{entity.Name}}SaveBodyAsync({{entity.Name}}SaveBodyDTO saveBodyDTO)
        {
            Normalize{{entity.Name}}SaveBody(saveBodyDTO);

            FieldErrors fieldErrors = new FieldErrors();
            Add{{entity.Name}}GeneratedFieldErrors(saveBodyDTO, "", "", fieldErrors);
            fieldErrors.ThrowIfAny();

            await Add{{entity.Name}}ValidateFieldErrorsAsync(saveBodyDTO, "", fieldErrors);
            fieldErrors.ThrowIfAny();
        }

        /// <summary>
        /// The Write step of a save. It runs no Normalize and no Validate. Call it only after
        /// authorization, with a body that NormalizeAndValidate{{entity.Name}}SaveBodyAsync passed.
        /// </summary>
        /// <example>
        /// await NormalizeAndValidateProductSaveBodyAsync(saveBodyDTO);
        /// ProductMainUIFormDTO saved = await WriteProductAndReturnMainUIFormDTO(saveBodyDTO);
        /// </example>
        public virtual async Task<{{entity.Name}}MainUIFormDTO> Write{{entity.Name}}AndReturnMainUIFormDTO({{entity.Name}}SaveBodyDTO saveBodyDTO)
        {
            return await UniqueViolation.WriteBodyAsync(nameof({{entity.Name}}), () => _deps.Context.WithTransactionAsync(async () =>
            {
                await OnBeforeSave{{entity.Name}}AndReturnMainUIFormDTO(saveBodyDTO);

                // The caller authorized the save, so the row write does not authorize again.
                var savedDTO = await Save{{entity.Name}}AndReturnDTO(saveBodyDTO.{{entity.Name}}DTO!, false, false);

{{string.Join("\n", GetOrderedOneToManyUpdateVariables(entity))}}
{{string.Join("\n", GetManyToManyMultiControlTypesUpdateMethods(entity, allEntities))}}
{{string.Join("\n", GetSimpleManyToManyTableLazyLoad(entity, allEntities))}}
{{string.Join("\n", GetComplexManyToManyListUpdateCalls(entity))}}

                var result = new {{entity.Name}}MainUIFormDTO
                {
                    {{entity.Name}}DTO = savedDTO,
{{string.Join("\n", GetOrderedOneToManySaveBodyDTOVariables(entity))}}
{{ServiceReadGenerator.GetMainUIFormDTOInitializationManyToManyPropertiesAfterSave(entity, allEntities)}}
{{string.Join("\n", GetComplexManyToManyListResultProperties(entity))}}
                };

                await OnAfterSave{{entity.Name}}AndReturnMainUIFormDTO(saveBodyDTO, result);

                return result;
            }));
        }

        /// <summary>
        /// Runs Normalize{{entity.Name}} on the body. Then it stamps the order and the parent key of each
        /// ordered item, and normalizes the item. So Validate sees the values that the write stores.
        /// </summary>
        public void Normalize{{entity.Name}}SaveBody({{entity.Name}}SaveBodyDTO saveBodyDTO)
        {
            Normalize{{entity.Name}}(saveBodyDTO);
{{string.Join("\n", GetOrderedOneToManyNormalizeCalls(entity))}}
        }

        /// <summary>
        /// Adds the refusals of the generated validators of the body at <paramref name="pointer"/>, of its
        /// complex many-to-many rows, and of each of its ordered items. <paramref name="parentForeignKeyName"/>
        /// names the key that a parent stamps at its write, so its refusal is not added. It is empty for a
        /// body that is saved on its own.
        /// </summary>
        public void Add{{entity.Name}}GeneratedFieldErrors({{entity.Name}}SaveBodyDTO saveBodyDTO, string pointer, string parentForeignKeyName, FieldErrors fieldErrors)
        {
            fieldErrors.Add(pointer, new {{entity.Name}}SaveBodyDTOValidationRules().Validate(saveBodyDTO));

            if (saveBodyDTO.{{entity.Name}}DTO != null)
            {
                FluentValidation.Results.ValidationResult dtoResult = new {{entity.Name}}DTOValidationRules().Validate(saveBodyDTO.{{entity.Name}}DTO);
                if (parentForeignKeyName.Length > 0)
                    dtoResult.Errors.RemoveAll(x => x.PropertyName == parentForeignKeyName);
                fieldErrors.Add(JsonPointer.Child(pointer, nameof({{entity.Name}}SaveBodyDTO.{{entity.Name}}DTO)), dtoResult);
            }
{{string.Join("\n", GetComplexManyToManyListFieldErrorsCalls(entity))}}
{{string.Join("\n", GetOrderedOneToManyGeneratedFieldErrorsCalls(entity))}}
        }

        /// <summary>
        /// Adds the refusals of Validate{{entity.Name}}Async for the body at <paramref name="pointer"/>, and
        /// of the Validate of each ordered item.
        /// </summary>
        public async Task Add{{entity.Name}}ValidateFieldErrorsAsync({{entity.Name}}SaveBodyDTO saveBodyDTO, string pointer, FieldErrors fieldErrors)
        {
            fieldErrors.Add(pointer, await Validate{{entity.Name}}Async(saveBodyDTO));
{{string.Join("\n", GetOrderedOneToManyValidateFieldErrorsCalls(entity))}}
        }

        /// <summary>
        /// The Normalize step of a {{entity.Name}} save. Override it to change the body in memory before it
        /// is validated and written. It runs in a save and in a dry run. It must not read or write the
        /// database or the network. A [Required] field that the server fills is set here.
        /// </summary>
        /// <example>
        /// protected override void NormalizeProduct(ProductSaveBodyDTO saveBodyDTO)
        /// {
        ///     saveBodyDTO.ProductDTO.Code = saveBodyDTO.ProductDTO.Code?.Trim().ToUpperInvariant();
        /// }
        /// </example>
        /// <param name="saveBodyDTO">The SaveBodyDTO to normalize in place</param>
        protected virtual void Normalize{{entity.Name}}({{entity.Name}}SaveBodyDTO saveBodyDTO) { }

        /// <summary>
        /// The Validate step of a {{entity.Name}} save. Override it to refuse a body, for example a value
        /// that another row holds. It runs in a save and in a dry run, after Normalize and after the
        /// generated validators pass. It may read the database and the network, and it never writes.
        /// Return each refusal under a JSON Pointer into <paramref name="saveBodyDTO"/>, for example
        /// <c>{{saveBodyPointerExample}}</c>. The save answers them as a 422.
        /// </summary>
        /// <example>
        /// protected override async Task&lt;FieldErrors&gt; ValidateProductAsync(ProductSaveBodyDTO saveBodyDTO)
        /// {
        ///     FieldErrors fieldErrors = new();
        ///     bool codeIsTaken = await _deps.Context.DbSet&lt;Product&gt;()
        ///         .AnyAsync(x => x.Code == saveBodyDTO.ProductDTO.Code &amp;&amp; x.Id != saveBodyDTO.ProductDTO.Id);
        ///     if (codeIsTaken)
        ///         fieldErrors.Add("/productDTO/code", "Another product holds this code.");
        ///     return fieldErrors;
        /// }
        /// </example>
        /// <param name="saveBodyDTO">The normalized SaveBodyDTO</param>
        protected virtual Task<FieldErrors> Validate{{entity.Name}}Async({{entity.Name}}SaveBodyDTO saveBodyDTO) => Task.FromResult(new FieldErrors());

{{string.Join("\n", GetOrderedOneToManyUpdateMethods(entity, allEntities))}}
{{string.Join("\n", GetSimpleManyToManyTableLazyLoadGetAllQueryHook(entity, allEntities))}}

        /// <summary>
        /// Lifecycle hook called before saving {{entity.Name}} with MainUIFormDTO. It is part of the write.
        /// Put a refusal in Validate{{entity.Name}}Async and a change of the body in
        /// Normalize{{entity.Name}}, so a dry run sees both.
        /// This method runs inside a database transaction.
        /// </summary>
        /// <param name="saveBodyDTO">The SaveBodyDTO containing entity and related data</param>
        protected virtual Task OnBeforeSave{{entity.Name}}AndReturnMainUIFormDTO({{entity.Name}}SaveBodyDTO saveBodyDTO) => Task.CompletedTask;

        /// <summary>
        /// Lifecycle hook called after saving {{entity.Name}} and after updating related collections.
        /// Override this method to add custom business logic after the main entity is saved.
        /// This method runs inside a database transaction.
        /// </summary>
        /// <param name="saveBodyDTO">The original SaveBodyDTO</param>
        /// <param name="mainUIFormDTO">The save result and DTO sent to the UI</param>
        protected virtual Task OnAfterSave{{entity.Name}}AndReturnMainUIFormDTO({{entity.Name}}SaveBodyDTO saveBodyDTO, {{entity.Name}}MainUIFormDTO mainUIFormDTO) => Task.CompletedTask;
""";
        }

        #region Ordered One To Many

        private static string GetParentForeignKeyName(SpiderlyClass entity, SpiderlyProperty property, SpiderlyClass extractedEntity) =>
            extractedEntity.GetManyToOnePropertyWithManyAttribute(entity.Name, property.Name).ResolveDTOForeignKeyName(extractedEntity);

        private static List<string> GetOrderedOneToManyNormalizeCalls(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                result.Add($$"""
            if (saveBodyDTO.{{entity.Name}}DTO != null)
                NormalizeOrdered{{property.Name}}For{{entity.Name}}(saveBodyDTO.{{entity.Name}}DTO.Id, saveBodyDTO.Ordered{{property.Name}}SaveBodyDTO);
""");
            }

            return result;
        }

        private static List<string> GetComplexManyToManyListFieldErrorsCalls(SpiderlyClass entity)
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

        private static List<string> GetOrderedOneToManyGeneratedFieldErrorsCalls(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                result.Add($$"""
            AddOrdered{{property.Name}}GeneratedFieldErrorsFor{{entity.Name}}(saveBodyDTO.Ordered{{property.Name}}SaveBodyDTO, JsonPointer.Child(pointer, nameof({{entity.Name}}SaveBodyDTO.Ordered{{property.Name}}SaveBodyDTO)), fieldErrors);
""");
            }

            return result;
        }

        private static List<string> GetOrderedOneToManyValidateFieldErrorsCalls(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                result.Add($$"""
            await AddOrdered{{property.Name}}ValidateFieldErrorsFor{{entity.Name}}Async(saveBodyDTO.Ordered{{property.Name}}SaveBodyDTO, JsonPointer.Child(pointer, nameof({{entity.Name}}SaveBodyDTO.Ordered{{property.Name}}SaveBodyDTO)), fieldErrors);
""");
            }

            return result;
        }

        private static List<string> GetOrderedOneToManyUpdateVariables(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                result.Add($$"""
                var savedOrdered{{property.Name}}MainUIFormDTO = await UniqueViolation.WriteUnderAsync(
                    JsonPointer.Child("", nameof({{entity.Name}}SaveBodyDTO.Ordered{{property.Name}}SaveBodyDTO)),
                    () => WriteOrdered{{property.Name}}For{{entity.Name}}(savedDTO.Id, saveBodyDTO.Ordered{{property.Name}}SaveBodyDTO));
""");
            }

            return result;
        }

        private static List<string> GetOrderedOneToManySaveBodyDTOVariables(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                result.Add($$"""
                    Ordered{{property.Name}}MainUIFormDTO = savedOrdered{{property.Name}}MainUIFormDTO,
""");
            }

            return result;
        }

        private static List<string> GetOrderedOneToManyUpdateMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in entity.GetOrderedOneToManyProperties())
            {
                SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, allEntities);
                string parentForeignKeyName = GetParentForeignKeyName(entity, property, extractedEntity);
                string idType = entity.GetIdType(allEntities);

                result.Add($$"""
        /// <summary>
        /// Updates the ordered {{property.Name}} of a {{entity.Name}} in the three steps of a save. It
        /// normalizes and validates every item, then writes them with WriteOrdered{{property.Name}}For{{entity.Name}}.
        /// A refusal throws a 422, keyed by the item's index, for example <c>/2/{{extractedEntity.Name.FirstCharToLower()}}DTO/name</c>.
        /// </summary>
        /// <param name="id">The ID of the parent {{entity.Name}} entity</param>
        /// <param name="orderedItemsDTO">List of SaveBodyDTOs in the desired order</param>
        /// <returns>List of saved {{extractedEntity.Name}}MainUIFormDTO in order</returns>
        public async virtual Task<List<{{extractedEntity.Name}}MainUIFormDTO>> UpdateOrdered{{property.Name}}For{{entity.Name}}({{idType}} id, List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO)
        {
            await NormalizeAndValidateOrdered{{property.Name}}For{{entity.Name}}Async(id, orderedItemsDTO);

            // A unique violation of the write answers as the validators do, checked again in a new scope.
            return await UniqueViolation.WriteAsync(
                () => WriteOrdered{{property.Name}}For{{entity.Name}}(id, orderedItemsDTO),
                scoped => scoped.GetRequiredService<{{entity.Name}}ServiceGenerated>().NormalizeAndValidateOrdered{{property.Name}}For{{entity.Name}}Async(id, orderedItemsDTO),
                _deps.ServiceProvider,
                _deps.Localizer);
        }

        /// <summary>
        /// The Normalize and Validate steps of UpdateOrdered{{property.Name}}For{{entity.Name}}. It writes nothing.
        /// A refusal throws a 422, keyed by the item's index.
        /// </summary>
        public async Task NormalizeAndValidateOrdered{{property.Name}}For{{entity.Name}}Async({{idType}} id, List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO)
        {
            NormalizeOrdered{{property.Name}}For{{entity.Name}}(id, orderedItemsDTO);

            FieldErrors fieldErrors = new FieldErrors();
            AddOrdered{{property.Name}}GeneratedFieldErrorsFor{{entity.Name}}(orderedItemsDTO, "", fieldErrors);
            fieldErrors.ThrowIfAny();

            await AddOrdered{{property.Name}}ValidateFieldErrorsFor{{entity.Name}}Async(orderedItemsDTO, "", fieldErrors);
            fieldErrors.ThrowIfAny();
        }

        /// <summary>
        /// Stamps each ordered {{property.Name}} item's OrderNumber (its list position) and its parent key,
        /// then runs the item's Normalize.
        /// </summary>
        public void NormalizeOrdered{{property.Name}}For{{entity.Name}}({{idType}} id, List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO)
        {
            var childService = _deps.ServiceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>();

            StampOrdered{{property.Name}}For{{entity.Name}}(id, orderedItemsDTO);

            foreach ({{extractedEntity.Name}}SaveBodyDTO itemSaveBodyDTO in orderedItemsDTO)
                childService.Normalize{{extractedEntity.Name}}SaveBody(itemSaveBodyDTO);
        }

        /// <summary>
        /// Adds the refusals of the generated validators of each ordered {{property.Name}} item, under its index
        /// below <paramref name="pointer"/>. The parent key is not refused: the write stamps it.
        /// </summary>
        public void AddOrdered{{property.Name}}GeneratedFieldErrorsFor{{entity.Name}}(List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO, string pointer, FieldErrors fieldErrors)
        {
            var childService = _deps.ServiceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>();

            for (int i = 0; i < orderedItemsDTO.Count; i++)
                childService.Add{{extractedEntity.Name}}GeneratedFieldErrors(orderedItemsDTO[i], JsonPointer.Child(pointer, i), "{{parentForeignKeyName}}", fieldErrors);
        }

        /// <summary>
        /// Adds the refusals of the Validate of each ordered {{property.Name}} item, under its index below
        /// <paramref name="pointer"/>.
        /// </summary>
        public async Task AddOrdered{{property.Name}}ValidateFieldErrorsFor{{entity.Name}}Async(List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO, string pointer, FieldErrors fieldErrors)
        {
            var childService = _deps.ServiceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>();

            for (int i = 0; i < orderedItemsDTO.Count; i++)
                await childService.Add{{extractedEntity.Name}}ValidateFieldErrorsAsync(orderedItemsDTO[i], JsonPointer.Child(pointer, i), fieldErrors);
        }

        /// <summary>
        /// The Write step of the ordered {{property.Name}}. It deletes the items that are not in the list.
        /// Then it writes each kept item through the child's own Write{{extractedEntity.Name}}AndReturnMainUIFormDTO,
        /// so the child's related collections and save hooks behave the same, standalone or inline. It runs no
        /// Validate: call it only with items that were normalized and validated.
        /// </summary>
        /// <param name="id">The ID of the parent {{entity.Name}} entity</param>
        /// <param name="orderedItemsDTO">List of SaveBodyDTOs in the desired order</param>
        /// <returns>List of saved {{extractedEntity.Name}}MainUIFormDTO in order</returns>
        public async virtual Task<List<{{extractedEntity.Name}}MainUIFormDTO>> WriteOrdered{{property.Name}}For{{entity.Name}}({{idType}} id, List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO)
        {
            var orderedItemIds = orderedItemsDTO.Select(x => x.{{extractedEntity.Name}}DTO!.Id).ToList();

            return await _deps.Context.WithTransactionAsync(async () =>
            {
                await _deps.Context.DbSet<{{extractedEntity.Name}}>().Where(x => {{extractedEntity.GetManyToOnePropertyWithManyAttribute(entity.Name, property.Name).GetForeignKeyAccessExpression(extractedEntity, allEntities)}} == id && orderedItemIds.Contains(x.Id) == false).ExecuteDeleteAsync();

                var childService = _deps.ServiceProvider.GetRequiredService<{{extractedEntity.Name}}ServiceGenerated>();
                var savedOrderedItemsDTO = new List<{{extractedEntity.Name}}MainUIFormDTO>();

                // A new parent got its id only now, so the parent key is stamped again.
                StampOrdered{{property.Name}}For{{entity.Name}}(id, orderedItemsDTO);

                for (int i = 0; i < orderedItemsDTO.Count; i++)
                {
                    {{extractedEntity.Name}}SaveBodyDTO itemSaveBodyDTO = orderedItemsDTO[i];
                    // The delegation is load-bearing (see this method's summary) — don't swap back to the
                    // scalars-only Save{{extractedEntity.Name}}AndReturnDTO.
                    savedOrderedItemsDTO.Add(await UniqueViolation.WriteUnderAsync(
                        JsonPointer.Child("", i),
                        () => childService.Write{{extractedEntity.Name}}AndReturnMainUIFormDTO(itemSaveBodyDTO)));
                }

                return savedOrderedItemsDTO;
            });
        }

        private static void StampOrdered{{property.Name}}For{{entity.Name}}({{idType}} id, List<{{extractedEntity.Name}}SaveBodyDTO> orderedItemsDTO)
        {
            for (int i = 0; i < orderedItemsDTO.Count; i++)
            {
                var itemDTO = orderedItemsDTO[i].{{extractedEntity.Name}}DTO;
                if (itemDTO == null)
                    continue;

                itemDTO.OrderNumber = i + 1;
                itemDTO.{{parentForeignKeyName}} = id;
            }
        }
""");
            }

            return result;
        }

        #endregion


        #region Many To Many

        private static List<string> GetManyToManyMultiControlTypesUpdateMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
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

        private static List<string> GetSimpleManyToManyTableLazyLoad(SpiderlyClass entity, List<SpiderlyClass> entities)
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

        private static List<string> GetSimpleManyToManyTableLazyLoadGetAllQueryHook(SpiderlyClass entity, List<SpiderlyClass> entities)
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

        private static List<string> GetComplexManyToManyListUpdateCalls(SpiderlyClass entity)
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

        private static List<string> GetComplexManyToManyListResultProperties(SpiderlyClass entity)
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

        #endregion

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
            List<SpiderlyProperty> properties = entityClass.Properties
                .Where(prop => prop.IsForeignKeyReferenceNav())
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

        /// <summary>
        /// The C# expression for the key prefix of a property's plain BLOB path. A custom
        /// <c>KeyPrefix</c> binds here only for a non-editor property — on an editor property the
        /// custom prefix belongs to the editor-image path (see
        /// <see cref="GetEditorImageKeyPrefixExpression"/>) and this vestigial path keeps the
        /// default, so the two effective prefixes stay disjoint. Defaults are composed from
        /// <c>nameof</c> so entity/property renames keep generated keys in step; the runtime
        /// twin of that composition is <c>BlobKeyConventions.DefaultKeyPrefix</c>.
        /// </summary>
        internal static string GetBlobKeyPrefixExpression(SpiderlyClass entity, SpiderlyProperty property)
        {
            string? customPrefix = property.GetBlobKeyPrefix();

            if (customPrefix != null && !property.IsEditorImageProperty())
                return $"\"{customPrefix}\"";

            return $"nameof({entity.Name}) + \"/\" + nameof({entity.Name}.{property.Name})";
        }

        /// <summary>
        /// The C# expression for the key prefix of an editor property's inline-image bucket. Only
        /// reached for properties <see cref="Helpers.GetEditorImageProperties"/> returned, so a
        /// custom <c>KeyPrefix</c> always binds here.
        /// </summary>
        internal static string GetEditorImageKeyPrefixExpression(SpiderlyClass entity, SpiderlyProperty property)
        {
            string? customPrefix = property.GetBlobKeyPrefix();

            return customPrefix != null
                ? $"\"{customPrefix}\""
                : $"nameof({entity.Name}) + \"/\" + nameof({entity.Name}.{property.Name}) + \"Image\"";
        }

        private static List<string> GetNonActiveDeleteBlobMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                if (property.HasRetainReplacedBlobsAttribute())
                    continue;

                result.Add($$"""
                await {{ServicesGenerator.GetFileManagerServiceField(property)}}.DeleteNonActiveBlobs(dto.{{property.Name}}, {{GetBlobKeyPrefixExpression(entity, property)}}, poco.Id.ToString());
""");
            }

            return result;
        }

        /// <summary>
        /// Emits code that — once the entity has a real id — moves blobs uploaded into the
        /// `_tmp/` staging prefix to their permanent entity-scoped path. No-op for blobs
        /// already at their permanent path (the move method short-circuits). The trailing
        /// SaveChanges is guarded by a flag so the common no-staged-upload path doesn't
        /// incur a pointless round-trip.
        /// </summary>
        private static List<string> GetMoveStagedBlobMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperties = Helpers.GetBlobProperties(entity.Properties);

            if (blobProperties.Count == 0)
                return result;

            result.Add("                bool anyBlobMoved = false;");

            foreach (SpiderlyProperty property in blobProperties)
            {
                result.Add($$"""
                if (!string.IsNullOrEmpty(poco.{{property.Name}}))
                {
                    string moved{{property.Name}} = await {{ServicesGenerator.GetFileManagerServiceField(property)}}.MoveBlobToEntityPathAsync(poco.{{property.Name}}, {{GetBlobKeyPrefixExpression(entity, property)}}, poco.Id.ToString(), () => GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(poco.Id));
                    if (moved{{property.Name}} != poco.{{property.Name}})
                    {
                        poco.{{property.Name}} = moved{{property.Name}};
                        dto.{{property.Name}} = moved{{property.Name}};
                        anyBlobMoved = true;
                    }
                }
""");
            }

            result.Add("                if (anyBlobMoved) await _deps.Context.SaveChangesAsync();");

            return result;
        }

        private static List<string> GetNonActiveDeleteEditorImageMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                if (property.HasRetainReplacedBlobsAttribute())
                    continue;

                result.Add($$"""
                List<string> active{{property.Name}}ImageUrls = HtmlImageUrls.ExtractImageUrlsFromHtml(dto.{{property.Name}});
                await _s3PublicStorageService.DeleteNonActiveEditorImages(active{{property.Name}}ImageUrls, {{GetEditorImageKeyPrefixExpression(entity, property)}}, poco.Id.ToString());
""");
            }

            return result;
        }

        internal static List<string> GetUploadBlobMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            List<string> result = new();

            string entityIdType = entity.GetIdType(allEntities);

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                result.Add($$"""
        /// <summary>
        /// Uploads a blob/file for the {{property.Name}} property of {{entity.Name}}.
        /// Automatically optimizes images before upload. The entity ID is extracted from the filename.
        /// </summary>
        /// <param name="file">The file to upload</param>
        /// <param name="authorizeUpdate">Whether to perform authorization check for Update operation</param>
        /// <param name="authorizeInsert">Whether to perform authorization check for Insert operation</param>
        /// <param name="dryRun">When true, the upload authorizes and checks the file (an image also through <c>ValidateImageFor{{property.Name}}Of{{entity.Name}}</c>), then stops: it runs no <c>OnBefore…</c> hook and stores no file</param>
        /// <returns>The filename in storage, or an empty string for a dry run</returns>
        public virtual async Task<string> Upload{{property.Name}}For{{entity.Name}}(IFormFile file, bool authorizeUpdate, bool authorizeInsert, bool dryRun = false)
        {
            {{entityIdType}} id = FileNameParts.GetObjectIdFromFileName<{{entityIdType}}>(file.FileName);

            await OnBefore{{property.Name}}BlobFor{{entity.Name}}UploadIsAuthorized(file, id);

            if (id > 0 && authorizeUpdate)
            {
                {{ServicesGenerator.GetAuthorizeEntityMethodCall($"{property.Name}For{entity.Name}", CrudCodes.Update, "id")}}
            }
            else if (authorizeInsert)
            {
                {{ServicesGenerator.GetAuthorizeEntityMethodCall($"{property.Name}For{entity.Name}", CrudCodes.Insert, "")}}
            }
{{GetUploadedFileValidation(property, entity)}}
            string fileName;

            using (Stream stream = file.OpenReadStream())
            {
                if (dryRun)
                {
                    // OnBefore hooks hold writes only, so a dry run stops before them and runs only the image check.
                    if (ImageOptimizer.IsOptimizableImage(file.ContentType))
                        await ValidateImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);

                    return string.Empty;
                }

                byte[] byteArray = await OnBefore{{property.Name}}BlobFor{{entity.Name}}IsUploaded(stream, file, id);

                string descriptiveName = id > 0 ? await GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(id) : string.Empty;

                // The optimize hook may have transcoded the bytes (rasters -> WebP by default), and the
                // storage key's extension + Content-Type are derived from this name.
                string uploadFileName = FileContentChecks.AlignExtensionWithContent(file.FileName, byteArray, file.ContentType);

                using (Stream updatedStream = new MemoryStream(byteArray))
                {
                    fileName = await {{ServicesGenerator.GetFileManagerServiceField(property)}}.UploadFileAsync(uploadFileName, {{GetBlobKeyPrefixExpression(entity, property)}}, id.ToString(), updatedStream, descriptiveName);
                }
            }

            return fileName;
        }

        /// <summary>
        /// Optional descriptive name for blobs uploaded to the {{property.Name}} property. When it returns a
        /// non-empty value, the value is slugified and becomes the human/SEO-readable part of the storage
        /// key (<c>{prefix}/{id}/{slug}-{suffix}.{ext}</c>); the default (empty) keeps the GUID-only key.
        /// Called with the owning entity's id on direct upload (id &gt; 0) and lazily at staged-blob
        /// promotion — typically overridden to return the entity's (or its parent's) slug or display name.
        /// </summary>
        /// <example>
        /// <code>
        /// public override async Task&lt;string&gt; GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}({{entityIdType}} id) =>
        ///     await _context.DbSet&lt;{{entity.Name}}&gt;().Where(x => x.Id == id).Select(x => x.Name).SingleAsync();
        /// </code>
        /// </example>
        public virtual Task<string> GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}({{entityIdType}} id) => Task.FromResult(string.Empty);

        /// <summary>
        /// Lifecycle hook called before blob upload is authorized. It sees only the file: a refusal of the
        /// {{entity.Name}} it belongs to goes in Validate{{entity.Name}}Async, which the save runs.
        /// </summary>
        /// <param name="file">The file being uploaded</param>
        /// <param name="id">The entity ID</param>
        public virtual Task OnBefore{{property.Name}}BlobFor{{entity.Name}}UploadIsAuthorized (IFormFile file, {{entityIdType}} id) => Task.CompletedTask;

        /// <summary>
        /// Lifecycle hook called before blob is uploaded to storage.
        /// Default implementation validates and optimizes images. Override to customize file processing.
        /// </summary>
        /// <param name="stream">The file stream</param>
        /// <param name="file">The form file</param>
        /// <param name="id">The entity ID</param>
        /// <returns>Processed file bytes</returns>
        public virtual async Task<byte[]> OnBefore{{property.Name}}BlobFor{{entity.Name}}IsUploaded (Stream stream, IFormFile file, {{entityIdType}} id)
        {
            if (ImageOptimizer.IsOptimizableImage(file.ContentType)) // rasters only — SVG can't go through the image reader, it passes through raw
            {
                await ValidateImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);
                stream.Position = 0;
                return await OptimizeImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);
            }
            else
            {
                return await StreamBytes.ReadAllBytesAsync(stream);
            }
        }

        /// <summary>
        /// Validates image dimensions and other constraints for the {{property.Name}} property.
        /// Override to customize validation logic (e.g., different dimension requirements, aspect ratio checks).
        /// </summary>
        /// <param name="stream">The image stream</param>
        /// <param name="file">The form file</param>
        /// <param name="id">The entity ID</param>
        {{GetValidateImageMember(property, entity.Name, entityIdType)}}

        /// <summary>
        /// Optimizes the image for the {{property.Name}} property.
        /// Override to customize optimization (e.g., different quality, resizing, format conversion).
        /// </summary>
        /// <param name="stream">The image stream</param>
        /// <param name="file">The form file</param>
        /// <param name="id">The entity ID</param>
        /// <returns>Optimized image bytes</returns>
        public virtual async Task<byte[]> OptimizeImageFor{{property.Name}}Of{{entity.Name}}(Stream stream, IFormFile file, {{entityIdType}} id)
        {
            return await UploadedFileChecks.OptimizeUploadedImage(stream, _deps.Localizer);
        }
"""
);
            }

            return result;
        }

        /// <summary>
        /// The image-validation hook. Its body exists only when the property declares dimensions, so emitting
        /// <c>async Task</c> unconditionally left an <c>async</c> method with no <c>await</c> — a CS1998 in
        /// generated code, which a consumer cannot suppress. Expression-bodied when there is nothing to
        /// validate; still overridable as <c>async</c> either way, since the override's signature is
        /// <c>Task</c>.
        /// </summary>
        private static string GetValidateImageMember(SpiderlyProperty property, string entityName, string entityIdType)
        {
            string dimensionsValidation = GetImageDimensionsValidation(property);

            if (string.IsNullOrWhiteSpace(dimensionsValidation))
            {
                return $"public virtual Task ValidateImageFor{property.Name}Of{entityName}(Stream stream, IFormFile file, {entityIdType} id) => Task.CompletedTask;";
            }

            return $$"""
public virtual async Task ValidateImageFor{{property.Name}}Of{{entityName}}(Stream stream, IFormFile file, {{entityIdType}} id)
        {
{{dimensionsValidation}}
        }
""";
        }

        private static string GetImageDimensionsValidation(SpiderlyProperty property)
        {
            int imageWidth = property.GetImageWidth();
            int imageHeight = property.GetImageHeight();

            if (imageWidth == 0 && imageHeight == 0)
                return "";

            return $"""
            await UploadedFileChecks.ValidateUploadedImageDimensions(stream, width: {imageWidth}, height: {imageHeight}, _deps.Localizer);
""";
        }

        /// <summary>
        /// Emits the file attributes' check of a generated upload: the size limit (<c>[MaxFileSize]</c>, 20 MB
        /// when absent), the declared MIME type and the content sniffed from the bytes (<c>[AcceptedFileTypes]</c>).
        /// Spiderly.Shared's <c>UploadedFileChecks.ValidateUploadedFile</c> answers a refusal as a 422 field error at the file, in a
        /// dry run and a real upload alike. MIME types are the attribute's values that hold a '/': extensions like
        /// ".pdf" are dropped. The attribute is mandatory on every blob property: missing or extension-only values
        /// raise <see cref="SpiderlyDiagnostics.BlobPropertyMissingAcceptedFileTypes"/> (<c>SPIDERLY014</c>), so the
        /// build fails until an explicit whitelist is declared.
        /// </summary>
        private static string GetUploadedFileValidation(SpiderlyProperty property, SpiderlyClass entity)
        {
            int maxFileSize = property.GetMaxFileSize();

            if (maxFileSize == 0)
                maxFileSize = 20_000_000; // 20 MB default when [MaxFileSize] not specified

            List<string>? attributeValues = property.GetAcceptedFileTypes();
            List<string>? mimeTypes = attributeValues?
                .Where(v => v.Contains('/'))
                .ToList();

            if (mimeTypes == null || mimeTypes.Count == 0)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.BlobPropertyMissingAcceptedFileTypes,
                    property.Location ?? entity.Location,
                    entity.Name, property.Name);
            }

            string joined = string.Join(", ", mimeTypes.Select(t => $"\"{t}\""));

            return $$"""

            await UploadedFileChecks.ValidateUploadedFile(file, {{maxFileSize}}, new[] { {{joined}} }, _deps.Localizer);
""";
        }

        internal static List<string> GetUploadEditorImageMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            List<string> result = new();

            string entityIdType = entity.GetIdType(allEntities);

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                result.Add($$"""
        /// <summary>
        /// Uploads an image of the {{property.Name}} editor of {{entity.Name}}, optimized, and answers its URL and size.
        /// </summary>
        /// <param name="dryRun">When true, the upload authorizes, checks the file and measures the image, then stops: it stores no file and answers an empty URL</param>
        public virtual async Task<EditorImageUploadResultDTO> Upload{{property.Name}}ImageFor{{entity.Name}}(IFormFile file, bool authorizeUpdate, bool authorizeInsert, bool dryRun = false)
        {
            {{entityIdType}} id = FileNameParts.GetObjectIdFromFileName<{{entityIdType}}>(file.FileName);

            if (id > 0 && authorizeUpdate)
            {
                {{ServicesGenerator.GetAuthorizeEntityMethodCall($"{property.Name}ImageFor{entity.Name}", CrudCodes.Update, "id")}}
            }
            else if (authorizeInsert)
            {
                {{ServicesGenerator.GetAuthorizeEntityMethodCall($"{property.Name}ImageFor{entity.Name}", CrudCodes.Insert, "")}}
            }
{{GetUploadedFileValidation(property, entity)}}
            string imageUrl = string.Empty;
            int imageWidth;
            int imageHeight;

            using (Stream stream = file.OpenReadStream())
            {
                byte[] byteArray;

                if (ImageOptimizer.IsOptimizableImage(file.ContentType))
                {
                    (byteArray, imageWidth, imageHeight) = await UploadedFileChecks.OptimizeUploadedImageWithDimensions(stream, _deps.Localizer);
                }
                else
                {
                    // SVG: no image decode — upload as-is; intrinsic size best-effort (0,0 when unknown)
                    (imageWidth, imageHeight) = SvgImage.GetSvgDimensions(stream);
                    byteArray = await StreamBytes.ReadAllBytesAsync(stream);
                }

                if (!dryRun)
                {
                    string descriptiveName = id > 0 ? await GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(id) : string.Empty;

                    // Rasters were just transcoded to WebP — the key's extension + Content-Type follow the bytes.
                    string uploadFileName = FileContentChecks.AlignExtensionWithContent(file.FileName, byteArray, file.ContentType);

                    using (Stream updatedStream = new MemoryStream(byteArray))
                    {
                        imageUrl = await _s3PublicStorageService.UploadFileAsync(uploadFileName, {{GetEditorImageKeyPrefixExpression(entity, property)}}, id.ToString(), updatedStream, descriptiveName);
                    }
                }
            }

            return new EditorImageUploadResultDTO
            {
                Url = imageUrl,
                Width = imageWidth,
                Height = imageHeight,
            };
        }
""");
            }

            return result;
        }
    }
}
