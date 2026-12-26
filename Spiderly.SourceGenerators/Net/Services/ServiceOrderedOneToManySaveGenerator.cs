using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the save of an entity's ordered one-to-many items: the calls in the parent's save, and the
    /// UpdateOrdered…, NormalizeAndValidateOrdered…, WriteOrdered… and StampOrdered… members.
    /// </summary>
    internal static class ServiceOrderedOneToManySaveGenerator
    {
        private static string GetParentForeignKeyName(SpiderlyClass entity, SpiderlyProperty property, SpiderlyClass extractedEntity) =>
            extractedEntity.GetManyToOnePropertyWithManyAttribute(entity.Name, property.Name).ResolveDTOForeignKeyName(extractedEntity);

        internal static List<string> GetOrderedOneToManyNormalizeCalls(SpiderlyClass entity)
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

        internal static List<string> GetOrderedOneToManyGeneratedFieldErrorsCalls(SpiderlyClass entity)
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

        internal static List<string> GetOrderedOneToManyValidateFieldErrorsCalls(SpiderlyClass entity)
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

        internal static List<string> GetOrderedOneToManyUpdateVariables(SpiderlyClass entity)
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

        internal static List<string> GetOrderedOneToManySaveBodyDTOVariables(SpiderlyClass entity)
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

        internal static List<string> GetOrderedOneToManyUpdateMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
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
    }
}
