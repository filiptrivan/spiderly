using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the three-step save of a SaveBodyDTO: Save{Entity}AndReturnMainUIFormDTO, its dry run,
    /// its Normalize and Validate steps, its Write step and their hooks.
    /// </summary>
    internal static class ServiceMainUIFormSaveGenerator
    {
        internal static string GetSaveAndReturnMainUIFormDTOData(SpiderlyClass entity, List<SpiderlyClass> allEntities)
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

            await NormalizeAndValidate{{entity.Name}}SaveBodyAsync(saveBodyDTO);{{ServiceBlobSaveGenerator.GetDryRunFileCheck(entity)}}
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

{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManyUpdateVariables(entity))}}
{{string.Join("\n", ServiceManyToManySaveGenerator.GetManyToManyMultiControlTypesUpdateMethods(entity, allEntities))}}
{{string.Join("\n", ServiceManyToManySaveGenerator.GetSimpleManyToManyTableLazyLoad(entity, allEntities))}}
{{string.Join("\n", ServiceManyToManySaveGenerator.GetComplexManyToManyListUpdateCalls(entity))}}

                var result = new {{entity.Name}}MainUIFormDTO
                {
                    {{entity.Name}}DTO = savedDTO,
{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManySaveBodyDTOVariables(entity))}}
{{ServiceReadGenerator.GetMainUIFormDTOInitializationManyToManyPropertiesAfterSave(entity, allEntities)}}
{{string.Join("\n", ServiceManyToManySaveGenerator.GetComplexManyToManyListResultProperties(entity))}}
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
{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManyNormalizeCalls(entity))}}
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
{{string.Join("\n", ServiceManyToManySaveGenerator.GetComplexManyToManyListFieldErrorsCalls(entity))}}
{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManyGeneratedFieldErrorsCalls(entity))}}
        }

        /// <summary>
        /// Adds the refusals of Validate{{entity.Name}}Async for the body at <paramref name="pointer"/>, and
        /// of the Validate of each ordered item.
        /// </summary>
        public async Task Add{{entity.Name}}ValidateFieldErrorsAsync({{entity.Name}}SaveBodyDTO saveBodyDTO, string pointer, FieldErrors fieldErrors)
        {
            fieldErrors.Add(pointer, await Validate{{entity.Name}}Async(saveBodyDTO));
{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManyValidateFieldErrorsCalls(entity))}}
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

{{string.Join("\n", ServiceOrderedOneToManySaveGenerator.GetOrderedOneToManyUpdateMethods(entity, allEntities))}}
{{string.Join("\n", ServiceManyToManySaveGenerator.GetSimpleManyToManyTableLazyLoadGetAllQueryHook(entity, allEntities))}}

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
    }
}
