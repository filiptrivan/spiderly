using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the save's and the delete's file steps, through the runtime's <c>SaveFileStep</c>: the check of each
    /// changed address, the move of a staged one under its key prefix, the mark of each written address, and the
    /// delete after the commit of each replaced or deleted row's file.
    /// <para>
    /// A file column is a blob column that is no editor column: its value is one address. An editor column's value
    /// is HTML, so it gets only the mark of the image addresses it holds.
    /// </para>
    /// </summary>
    internal static class ServiceBlobSaveGenerator
    {
        internal const string SaveFileStepField = "_saveFileStep";

        internal const string SaveFileStepType = "global::Spiderly.Shared.Media.SaveFileStep";

        /// <summary>The blob columns whose value is one address.</summary>
        internal static List<SpiderlyProperty> GetFileColumns(SpiderlyClass entity) =>
            Helpers.GetBlobProperties(entity.Properties).Where(x => !x.IsEditorImageProperty()).ToList();

        private static List<SpiderlyProperty> GetFileAndEditorColumns(SpiderlyClass entity) =>
            Helpers.GetBlobProperties(entity.Properties).Concat(Helpers.GetEditorImageProperties(entity.Properties)).Distinct().ToList();

        /// <summary>Whether the entity's service needs the save's file step.</summary>
        internal static bool NeedsSaveFileStep(SpiderlyClass entity) => GetFileAndEditorColumns(entity).Count > 0;

        /// <summary>
        /// Declares the address each file and editor column holds before the write, null for a new row. Each line
        /// ends with its newline, so an entity with no such column gets no blank line.
        /// </summary>
        internal static string GetCurrentAddressDeclarations(SpiderlyClass entity, NullableContextOptions nullableContext) =>
            Lines(GetFileAndEditorColumns(entity)
                .Select(property => $"                string{nullableContext.NullableSuffix()} current{property.Name} = null;"));

        /// <summary>
        /// Reads the current addresses from the loaded row, then checks the changed ones, before the DTO is mapped
        /// onto the row.
        /// </summary>
        internal static string GetUpdateFileChecks(SpiderlyClass entity)
        {
            List<string> result = GetFileAndEditorColumns(entity)
                .Select(property => $"                    current{property.Name} = poco.{property.Name};")
                .ToList();

            if (GetFileColumns(entity).Count > 0)
                result.Add($"                    await Check{entity.Name}FileAddressesAsync(dto, poco);");

            return Lines(result);
        }

        internal static string GetInsertFileChecks(SpiderlyClass entity) =>
            GetFileColumns(entity).Count == 0 ? "" : Lines(new[] { $"                    await Check{entity.Name}FileAddressesAsync(dto, null);" });

        private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + "\n"));

        /// <summary>
        /// The check method of the file columns, which a save and its dry run call. See <c>SaveFileStep.CheckAsync</c>.
        /// </summary>
        internal static string GetCheckFileAddressesMethod(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            List<SpiderlyProperty> fileColumns = GetFileColumns(entity);
            if (fileColumns.Count == 0)
                return "";

            IEnumerable<string> checks = fileColumns.Select(property => $$"""
            await {{SaveFileStepField}}.CheckAsync({{ServicesGenerator.GetFileManagerServiceField(property)}}, {{BlobKeyPrefixExpression.ForBlob(entity, property)}}, current?.{{property.Name}}, dto.{{property.Name}}, JsonPointer.Child(dtoPointer, nameof({{entity.Name}}DTO.{{property.Name}})), fieldErrors);
""");

            return $$"""


        /// <summary>
        /// The check of the save's file step for each blob column of a {{entity.Name}} whose address changes: it must be
        /// on its storage's host, and an address with no Upload record must answer a HEAD. A save and its dry run
        /// call it. A refusal throws a SpiderlyValidationException (a 422).
        /// </summary>
        /// <param name="dto">The {{entity.Name}}DTO the save writes.</param>
        /// <param name="current">The stored row, or null for a new row.</param>
        protected async Task Check{{entity.Name}}FileAddressesAsync({{entity.Name}}DTO dto, {{entity.Name}}{{nullableContext.NullableSuffix()}} current)
        {
            FieldErrors fieldErrors = new FieldErrors();
            string dtoPointer = JsonPointer.Child("", nameof({{entity.Name}}SaveBodyDTO.{{entity.Name}}DTO));
{{string.Join("\n", checks)}}
            fieldErrors.ThrowIfAny();
        }
""";
        }

        /// <summary>The dry run's call of the check, over the stored row it reads.</summary>
        internal static string GetDryRunFileCheck(SpiderlyClass entity)
        {
            if (entity.IsAbstract || entity.IsReadonlyObject() || GetFileColumns(entity).Count == 0)
                return "";

            return $$"""

            if (saveBodyDTO.{{entity.Name}}DTO != null)
            {
                {{entity.Name}}DTO dto = saveBodyDTO.{{entity.Name}}DTO;
                await Check{{entity.Name}}FileAddressesAsync(dto, dto.Id > 0 ? await _deps.Context.DbSet<{{entity.Name}}>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == dto.Id) : null);
            }
""";
        }

        /// <summary>
        /// Emits code that — once the entity has a real id — moves blobs uploaded into the
        /// `_tmp/` staging prefix to their permanent entity-scoped path. No-op for blobs
        /// already at their permanent path (the move method short-circuits). The trailing
        /// SaveChanges is guarded by a flag so the common no-staged-upload path doesn't
        /// incur a pointless round-trip.
        /// </summary>
        internal static List<string> GetMoveStagedBlobMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperties = GetFileColumns(entity);

            if (blobProperties.Count == 0)
                return result;

            result.Add("                bool anyBlobMoved = false;");

            foreach (SpiderlyProperty property in blobProperties)
            {
                result.Add($$"""
                if (!string.IsNullOrEmpty(poco.{{property.Name}}))
                {
                    string moved{{property.Name}} = await {{ServicesGenerator.GetFileManagerServiceField(property)}}.MoveBlobToEntityPathAsync(poco.{{property.Name}}, {{BlobKeyPrefixExpression.ForBlob(entity, property)}}, poco.Id.ToString(), () => GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(poco.Id));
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

        /// <summary>
        /// After the row's write: marks each written address used, and queues the replaced file's delete after the
        /// commit, except in a <c>[RetainReplacedBlobs]</c> column.
        /// </summary>
        internal static List<string> GetWrittenFileSteps(SpiderlyClass entity)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in GetFileColumns(entity))
            {
                result.Add($"                await {SaveFileStepField}.WrittenAsync(current{property.Name}, poco.{property.Name});");
                if (!property.HasRetainReplacedBlobsAttribute())
                    result.Add($"                {SaveFileStepField}.Replaced({ServicesGenerator.GetFileManagerServiceField(property)}, current{property.Name}, poco.{property.Name});");
            }

            return result;
        }

        /// <summary>
        /// After the app's write hooks and the row's write: marks used each image address that an editor column's
        /// HTML holds on its storage's host.
        /// </summary>
        internal static List<string> GetEditorWrittenSteps(SpiderlyClass entity) =>
            Helpers.GetEditorImageProperties(entity.Properties)
                .Select(property => $"                await {SaveFileStepField}.EditorWrittenAsync({ServicesGenerator.GetFileManagerServiceField(property)}, current{property.Name}, poco.{property.Name});")
                .ToList();

        /// <summary>
        /// In a delete, before the rows go: queues the delete after the commit of each file the rows hold in a column
        /// without <c>[RetainReplacedBlobs]</c>. It reads no editor column.
        /// </summary>
        internal static string GetRowDeleteFileSteps(SpiderlyClass entity, string idListVariable)
        {
            List<SpiderlyProperty> deleted = GetFileColumns(entity).Where(x => !x.HasRetainReplacedBlobsAttribute()).ToList();
            if (deleted.Count == 0)
                return "";

            string projection = string.Join(", ", deleted.Select(x => $"x.{x.Name}"));
            IEnumerable<string> steps = deleted.Select(property =>
                $"                    {SaveFileStepField}.RowDeleted({ServicesGenerator.GetFileManagerServiceField(property)}, files.{property.Name});");

            return $$"""

                // The files of the deleted rows go after the commit, unless a row holds them.
                foreach (var files in await _deps.Context.DbSet<{{entity.Name}}>().AsNoTracking().Where(x => {{idListVariable}}.Contains(x.Id)).Select(x => new { {{projection}} }).ToListAsync())
                {
{{string.Join("\n", steps)}}
                }

""";
        }
    }
}
