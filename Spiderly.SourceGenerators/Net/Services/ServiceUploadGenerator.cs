using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the upload members of an entity's generated service: a blob column's upload and its hooks, and an editor
    /// column's image upload. Each upload hands the posted bytes to the media store (<c>IMediaStore.PutAsync</c>), which
    /// puts the file at its final address, and answers the address and the picture's size (<c>UploadedFileDTO</c>).
    /// The file's name is never read: the address comes from the bytes and the caller's <c>name</c>.
    /// </summary>
    internal static class ServiceUploadGenerator
    {
        internal const string MediaStoreField = "_mediaStore";

        internal const string MediaStoreType = "global::Spiderly.Shared.Interfaces.IMediaStore";

        internal static List<string> GetUploadBlobMethods(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            List<string> result = new();

            foreach (SpiderlyProperty property in Helpers.GetBlobProperties(entity.Properties))
            {
                string uploadMethod = GetUploadMethod(
                    entity,
                    property,
                    nullableContext,
                    methodName: $"Upload{property.Name}For{entity.Name}",
                    authorizeMethod: Helpers.GetAuthorizeUploadMethodName($"{property.Name}For{entity.Name}"),
                    keyPrefix: BlobKeyPrefixExpression.ForBlob(entity, property),
                    storageType: ServicesGenerator.GetFileManagerServiceType(property),
                    beforeAuthorize: $"await OnBefore{property.Name}BlobFor{entity.Name}UploadIsAuthorized(file);",
                    columnCheck: $"(stored, mediaType, _) => Helper.IsOptimizableImage(mediaType) ? ValidateImageFor{property.Name}Of{entity.Name}(stored) : Task.CompletedTask");

                result.Add($$"""
{{uploadMethod}}

        /// <summary>
        /// Lifecycle hook called before the upload of a {{property.Name}} file is authorized. It sees only the file: a
        /// refusal of the {{entity.Name}} it belongs to goes in Validate{{entity.Name}}Async, which the save runs.
        /// </summary>
        /// <param name="file">The file being uploaded</param>
        /// <example>
        /// <code>
        /// public override Task OnBefore{{property.Name}}BlobFor{{entity.Name}}UploadIsAuthorized(IFormFile file) =&gt;
        ///     file.Length == 0 ? throw new BusinessException("The file is empty.") : Task.CompletedTask;
        /// </code>
        /// </example>
        public virtual Task OnBefore{{property.Name}}BlobFor{{entity.Name}}UploadIsAuthorized(IFormFile file) => Task.CompletedTask;

        /// <summary>
        /// The {{property.Name}} column's own check of a raster picture, after the app's Upload rule, in an upload and its
        /// dry run. A <c>BusinessException</c> refuses the picture with a 422 at <c>/file</c>. Override it for a check of
        /// this column only, such as an aspect ratio.
        /// </summary>
        /// <param name="bytes">The picture's bytes as the media store stores them.</param>
        /// <example>
        /// <code>
        /// public override Task ValidateImageFor{{property.Name}}Of{{entity.Name}}(byte[] bytes) =&gt;
        ///     ImageReader.Identify(bytes).Size.Width &lt; 600 ? throw new BusinessException("The picture is too narrow.") : Task.CompletedTask;
        /// </code>
        /// </example>
        {{GetValidateImageMember(property, entity.Name)}}
""");
            }

            return result;
        }

        /// <summary>
        /// One generated upload: the hook, the authorization, the file attributes' check, then the media store's Put (or
        /// its dry run) for the column.
        /// </summary>
        private static string GetUploadMethod(
            SpiderlyClass entity,
            SpiderlyProperty property,
            NullableContextOptions nullableContext,
            string methodName,
            string authorizeMethod,
            string keyPrefix,
            string storageType,
            string? beforeAuthorize,
            string columnCheck)
        {
            string acceptedTypes = GetAcceptedMimeTypesArray(property, entity);
            string beforeAuthorizeLine = beforeAuthorize == null ? "" : $"\n            {beforeAuthorize}\n";

            return $$"""
        /// <summary>
        /// Uploads a file for the {{property.Name}} column of {{entity.Name}}. The media store passes it through the app's
        /// Upload rule and puts it at its final address, <c>{prefix}/{slug(name)}-{hash}.{ext}</c>. A save then writes
        /// the answer's address in the column. The file's name is never read.
        /// </summary>
        /// <param name="file">The posted file.</param>
        /// <param name="name">Text for a readable address, such as the row's display name; null for the hash alone.</param>
        /// <param name="authorize">Whether the caller needs the Insert or the Update permission of {{entity.Name}}.</param>
        /// <param name="dryRun">When true, the upload runs every check and answers the address it would get, and puts no file.</param>
        /// <returns>The address, and the picture's width and height (null for a file that is no raster picture).</returns>
        public virtual async Task<UploadedFileDTO> {{methodName}}(IFormFile file, string{{nullableContext.NullableSuffix()}} name, bool authorize, bool dryRun = false)
        {{{beforeAuthorizeLine}}
            if (authorize)
                await _deps.AuthorizationService.{{authorizeMethod}}();

            {{GetUploadedFileValidation(property, entity)}}

            byte[] bytes;
            using (Stream stream = file.OpenReadStream())
            {
                bytes = await Helper.ReadAllBytesAsync(stream);
            }

            global::Spiderly.Shared.Media.MediaColumn column = new({{keyPrefix}}, typeof({{storageType}}), {{acceptedTypes}}, {{columnCheck}});
            global::Spiderly.Shared.Media.StoredMedia media = dryRun
                ? await {{MediaStoreField}}.DryRunPutAsync(bytes, column, name)
                : await {{MediaStoreField}}.PutAsync(bytes, column, name);

            return new UploadedFileDTO { Url = media.Address, Width = media.Width, Height = media.Height };
        }
""";
        }

        /// <summary>
        /// The image check hook. Its body exists only when the property declares dimensions, so emitting
        /// <c>async Task</c> unconditionally left an <c>async</c> method with no <c>await</c>: a CS1998 in
        /// generated code, which a consumer cannot suppress. Expression-bodied when there is nothing to
        /// check; still overridable as <c>async</c> either way, since the override's signature is <c>Task</c>.
        /// </summary>
        private static string GetValidateImageMember(SpiderlyProperty property, string entityName)
        {
            int imageWidth = property.GetImageWidth();
            int imageHeight = property.GetImageHeight();

            if (imageWidth == 0 && imageHeight == 0)
                return $"public virtual Task ValidateImageFor{property.Name}Of{entityName}(byte[] bytes) => Task.CompletedTask;";

            return $$"""
public virtual async Task ValidateImageFor{{property.Name}}Of{{entityName}}(byte[] bytes)
        {
            using (MemoryStream stream = new MemoryStream(bytes, writable: false))
            {
                await Helper.ValidateUploadedImageDimensions(stream, width: {{imageWidth}}, height: {{imageHeight}}, _deps.Localizer);
            }
        }
""";
        }

        /// <summary>
        /// Emits the file attributes' check of a generated upload: the size limit (<c>[MaxFileSize]</c>, 20 MB
        /// when absent), the declared MIME type and the content sniffed from the bytes (<c>[AcceptedFileTypes]</c>).
        /// Spiderly.Shared's <c>Helper.ValidateUploadedFile</c> answers a refusal as a 422 field error at the file, in a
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

            return $"await Helper.ValidateUploadedFile(file, {maxFileSize}, {GetAcceptedMimeTypesArray(property, entity)}, _deps.Localizer);";
        }

        /// <summary>The C# array of the property's accepted MIME types: the <c>[AcceptedFileTypes]</c> values that hold a '/'.</summary>
        private static string GetAcceptedMimeTypesArray(SpiderlyProperty property, SpiderlyClass entity)
        {
            List<string>? mimeTypes = property.GetAcceptedFileTypes()?
                .Where(v => v.Contains('/'))
                .ToList();

            if (mimeTypes == null || mimeTypes.Count == 0)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.BlobPropertyMissingAcceptedFileTypes,
                    property.Location ?? entity.Location,
                    entity.Name, property.Name);
            }

            return $"new[] {{ {string.Join(", ", mimeTypes.Select(t => $"\"{t}\""))} }}";
        }

        internal static List<string> GetUploadEditorImageMethods(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            return Helpers.GetEditorImageProperties(entity.Properties)
                .Select(property => GetUploadMethod(
                    entity,
                    property,
                    nullableContext,
                    methodName: $"Upload{property.Name}ImageFor{entity.Name}",
                    authorizeMethod: Helpers.GetAuthorizeUploadMethodName($"{property.Name}ImageFor{entity.Name}"),
                    keyPrefix: BlobKeyPrefixExpression.ForEditorImage(entity, property),
                    storageType: ServicesGenerator.GetFileManagerServiceType(property),
                    beforeAuthorize: null,
                    columnCheck: "null"))
                .ToList();
        }
    }
}
