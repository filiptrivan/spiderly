using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Emits the methods of a [ComplexManyToManyList] collection: one junction DTO per other-side entity,
    /// its update, its row validation and its defaults for a new entity.
    /// </summary>
    internal static class ServiceComplexManyToManyListGenerator
    {
        internal static string GetMethods(
            SpiderlyProperty oneToManyProperty,
            SpiderlyClass junctionEntity,
            SpiderlyProperty currentSideM2MProperty,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntityClasses)
        {
            string entityIdType = entity.GetIdType(allEntityClasses);

            SpiderlyProperty otherSideM2MProperty = junctionEntity.Properties
                .Where(x => x.HasM2MWithManyAttribute())
                .Single(x => x != currentSideM2MProperty);

            SpiderlyClass otherSideEntity = allEntityClasses.Single(x => x.Name == otherSideM2MProperty.Type.Name);
            string otherSideEntityIdType = otherSideEntity.GetIdType(allEntityClasses);

            string currentSideFKName = $"{currentSideM2MProperty.Name}Id";
            string otherSideFKName = $"{otherSideM2MProperty.Name}Id";

            // The two FK scalars are structural, not data: the current-side FK comes from the method's
            // id parameter and the other-side FK is guarded explicitly below. Mapping them from the DTO
            // crashed on the placeholder rows the generated form posts (their FKs are null by design).
            ILookup<bool, SpiderlyProperty> dataFieldsByServerOwned = junctionEntity.Properties
                .Where(p => !p.IsManyToOneType() && !p.Type.IsOneToManyType())
                .Where(p => p.Name != currentSideFKName && p.Name != otherSideFKName)
                .ToLookup(p => p.IsServerOwned(junctionEntity));
            List<SpiderlyProperty> writableFields = dataFieldsByServerOwned[false].ToList();
            List<SpiderlyProperty> serverOwnedFields = dataFieldsByServerOwned[true].ToList();

            // Without writable columns the update below can't tell a linked row from a placeholder
            // (the body does not decide a server-owned column) and would link every row on save — a simple
            // M2M collection is the right shape for that, so fail the build instead of generating it.
            if (writableFields.Count == 0)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ComplexManyToManyListWithoutWritableFields,
                    oneToManyProperty.Location ?? entity.Location,
                    junctionEntity.Name,
                    entity.Name);
            }

            string allFieldsNullCondition = string.Join(" && ", writableFields.Select(f => $"dto.{f.Name} == null"));

            List<string> requiredFieldGuards = new() { GetRequiredFieldGuard(otherSideFKName) };
            List<string> fieldAssignments = new();
            foreach (SpiderlyProperty field in writableFields)
            {
                // Ask the DTO-column mapping, don't infer from the entity type: since DTO nullability
                // keys off [Required], a '[Required] int' field is 'int' on both sides and '.Value'
                // there is a CS1061.
                bool needsValueAccess = !field.Type.IsNullable && field.IsDTOColumnNullable();
                // With a single writable field the placeholder skip already guarantees it's non-null;
                // with several, a partially-filled row must 422 on missing required fields, not 500 on .Value.
                // That guard runs in the row check, a method of its own, before the write, so the write's
                // '.Value' gets a '!': the compiler cannot follow the guard there (CS8629 under NRT-on).
                bool guarded = needsValueAccess && writableFields.Count > 1;
                if (guarded)
                    requiredFieldGuards.Add(GetRequiredFieldGuard(field.Name));

                string valueAccess = guarded ? "!.Value" : needsValueAccess ? ".Value" : "";
                fieldAssignments.Add($"                    poco.{field.Name} = dto.{field.Name}{valueAccess};");
            }

            string rowGuards = string.Join("\n\n", requiredFieldGuards);
            string writableFieldMappings = string.Join("\n", fieldAssignments);

            string storedRowsRead = "";
            string serverOwnedFieldMappings = "";
            string writableQualifier = "";
            if (serverOwnedFields.Count > 0)
            {
                storedRowsRead = $$"""
                // The delete below drops the [ReadOnly] and [SystemColumn] columns too, and the body must not write them.
                var storedRows = await _deps.Context.DbSet<{{junctionEntity.Name}}>()
                    .AsNoTracking()
                    .Where(x => {{currentSideM2MProperty.GetForeignKeyAccessExpression(junctionEntity, allEntityClasses)}} == id)
                    .Select(x => new { {{otherSideFKName}} = {{otherSideM2MProperty.GetForeignKeyAccessExpression(junctionEntity, allEntityClasses)}}, {{string.Join(", ", serverOwnedFields.Select(f => $"x.{f.Name}"))}} })
                    .ToListAsync();


""";
                serverOwnedFieldMappings = $$"""


                    var storedRow = storedRows.FirstOrDefault(x => x.{{otherSideFKName}} == dto.{{otherSideFKName}});
                    if (storedRow != null)
                    {
{{string.Join("\n", serverOwnedFields.Select(f => $"                        poco.{f.Name} = storedRow.{f.Name};"))}}
                    }
""";
                writableQualifier = " with no [ReadOnly] or [SystemColumn]";
            }

            return $$"""
        /// <summary>
        /// Retrieves all {{junctionEntity.Name}} DTOs for a {{entity.Name}}, including default records for {{otherSideEntity.Name}} entities without existing junction records.
        /// </summary>
        /// <param name="id">The ID of the {{entity.Name}} entity</param>
        /// <returns>List of {{junctionEntity.Name}}DTO for all {{otherSideEntity.Name}} entities</returns>
        public async virtual Task<List<{{junctionEntity.Name}}DTO>> Get{{oneToManyProperty.Name}}For{{entity.Name}}({{entityIdType}} id)
        {
            return await _deps.Context.WithTransactionAsync(async () =>
            {
                var allOtherSideEntries = await _deps.Context.DbSet<{{otherSideEntity.Name}}>()
                    .AsNoTracking()
                    .OrderBy(x => x.Id)
                    .Select(x => new { x.Id, DisplayName = x.{{ClassAnalyzer.GetDisplayNameProperty(otherSideEntity).AsNullForgivingProjection()}} })
                    .ToListAsync();

                var existingRecords = await _deps.Context.DbSet<{{junctionEntity.Name}}>()
                    .AsNoTracking()
                    .Where(x => {{currentSideM2MProperty.GetForeignKeyAccessExpression(junctionEntity, allEntityClasses)}} == id)
                    .ProjectToType<{{junctionEntity.Name}}DTO>(Mapper.{{junctionEntity.Name}}ProjectToConfig())
                    .ToListAsync();

                var result = new List<{{junctionEntity.Name}}DTO>();

                foreach (var otherSideEntry in allOtherSideEntries)
                {
                    var existing = existingRecords.FirstOrDefault(x => x.{{otherSideFKName}} == otherSideEntry.Id);
                    result.Add(existing ?? new {{junctionEntity.Name}}DTO { {{otherSideFKName}} = otherSideEntry.Id, {{otherSideM2MProperty.Name}}DisplayName = otherSideEntry.DisplayName });
                }

                return result;
            });
        }

        /// <summary>
        /// Updates all {{junctionEntity.Name}} records for a {{entity.Name}} by deleting existing records and inserting new ones.
        /// Rows whose additional columns{{writableQualifier}} are all null are skipped — the ComplexManyToManyList form posts a placeholder
        /// row for every {{otherSideEntity.Name}} without a record, and leaving a row blank (or blanking an existing one) means "no record".
        /// </summary>
        /// <param name="id">The ID of the {{entity.Name}} entity</param>
        /// <param name="dtos">List of {{junctionEntity.Name}}DTO to save</param>
        public async virtual Task Update{{oneToManyProperty.Name}}For{{entity.Name}}({{entityIdType}} id, List<{{junctionEntity.Name}}DTO> dtos)
        {
            FieldErrors fieldErrors = new FieldErrors();
            Add{{oneToManyProperty.Name}}FieldErrorsFor{{entity.Name}}(dtos, "", fieldErrors);
            fieldErrors.ThrowIfAny();

            await _deps.Context.WithTransactionAsync(async () =>
            {
{{storedRowsRead}}                await _deps.Context.DbSet<{{junctionEntity.Name}}>()
                    .Where(x => {{currentSideM2MProperty.GetForeignKeyAccessExpression(junctionEntity, allEntityClasses)}} == id)
                    .ExecuteDeleteAsync();

                foreach (var dto in dtos)
                {
                    if ({{allFieldsNullCondition}})
                        continue; // Placeholder row (Get/GetDefault emit one per {{otherSideEntity.Name}} without a record) — no data means no record.

                    var poco = new {{junctionEntity.Name}}();
{{writableFieldMappings}}{{serverOwnedFieldMappings}}

                    var entry = await _deps.Context.DbSet<{{junctionEntity.Name}}>().AddAsync(poco);

                    entry.Property("{{currentSideFKName}}").CurrentValue = id;
                    entry.Property("{{otherSideFKName}}").CurrentValue = dto.{{otherSideFKName}};
                }
            });
        }

        /// <summary>
        /// Adds the refusals of the {{oneToManyProperty.Name}} rows a save would write, each under its row's
        /// index below <paramref name="pointer"/>. A placeholder row (every additional column{{writableQualifier}} null) is skipped,
        /// as the write skips it. The save's Validate step and Update{{oneToManyProperty.Name}}For{{entity.Name}} both call it.
        /// </summary>
        public void Add{{oneToManyProperty.Name}}FieldErrorsFor{{entity.Name}}(List<{{junctionEntity.Name}}DTO> dtos, string pointer, FieldErrors fieldErrors)
        {
            var validationRules = new {{junctionEntity.Name}}DTOValidationRules();

            for (int i = 0; i < dtos.Count; i++)
            {
                var dto = dtos[i];
                if ({{allFieldsNullCondition}})
                    continue;

                string rowPointer = JsonPointer.Child(pointer, i);
                fieldErrors.Add(rowPointer, validationRules.Validate(dto));

{{rowGuards}}
            }
        }

        /// <summary>
        /// Returns default junction DTOs for all {{otherSideEntity.Name}} entities (without existing records).
        /// Used when creating a new {{entity.Name}} to pre-populate the ComplexManyToManyList form.
        /// </summary>
        /// <returns>List of {{junctionEntity.Name}}DTO with {{otherSideM2MProperty.Name}}Id and {{otherSideM2MProperty.Name}}DisplayName populated</returns>
        public async virtual Task<List<{{junctionEntity.Name}}DTO>> GetDefault{{oneToManyProperty.Name}}For{{entity.Name}}()
        {
            return await _deps.Context.WithTransactionAsync(async () =>
            {
                return await _deps.Context.DbSet<{{otherSideEntity.Name}}>()
                    .AsNoTracking()
                    .OrderBy(x => x.Id)
                    .Select(x => new {{junctionEntity.Name}}DTO
                    {
                        {{otherSideFKName}} = x.Id,
                        {{otherSideM2MProperty.Name}}DisplayName = x.{{ClassAnalyzer.GetDisplayNameProperty(otherSideEntity).AsNullForgivingProjection()}},
                    })
                    .ToListAsync();
            });
        }
""";
        }

        /// <summary>
        /// Emits the two-line "throw 422 when the posted DTO property is null" guard used inside the
        /// complex M2M update loop — one emission site so the exception shape can't drift per field.
        /// </summary>
        private static string GetRequiredFieldGuard(string propertyName) => $$"""
                if (dto.{{propertyName}} == null)
                    fieldErrors.Add(JsonPointer.Child(rowPointer, nameof(dto.{{propertyName}})), "{{propertyName}} is required.");
""";
    }
}
