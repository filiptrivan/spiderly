using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the upload members of an entity's generated service: a BLOB property's upload, its hooks
    /// and checks, and an editor property's image upload.
    /// </summary>
    internal static class ServiceUploadGenerator
    {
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
            {{entityIdType}} id = Helper.GetObjectIdFromFileName<{{entityIdType}}>(file.FileName);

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
                    if (Helper.IsOptimizableImage(file.ContentType))
                        await ValidateImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);

                    return string.Empty;
                }

                byte[] byteArray = await OnBefore{{property.Name}}BlobFor{{entity.Name}}IsUploaded(stream, file, id);

                string descriptiveName = id > 0 ? await GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(id) : string.Empty;

                // The optimize hook may have transcoded the bytes (rasters -> WebP by default), and the
                // storage key's extension + Content-Type are derived from this name.
                string uploadFileName = Helper.AlignExtensionWithContent(file.FileName, byteArray, file.ContentType);

                using (Stream updatedStream = new MemoryStream(byteArray))
                {
                    fileName = await {{ServicesGenerator.GetFileManagerServiceField(property)}}.UploadFileAsync(uploadFileName, {{ServiceBlobSaveGenerator.GetBlobKeyPrefixExpression(entity, property)}}, id.ToString(), updatedStream, descriptiveName);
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
            if (Helper.IsOptimizableImage(file.ContentType)) // rasters only — SVG can't go through the image reader, it passes through raw
            {
                await ValidateImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);
                stream.Position = 0;
                return await OptimizeImageFor{{property.Name}}Of{{entity.Name}}(stream, file, id);
            }
            else
            {
                return await Helper.ReadAllBytesAsync(stream);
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
            return await Helper.OptimizeUploadedImage(stream, _deps.Localizer);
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
            await Helper.ValidateUploadedImageDimensions(stream, width: {imageWidth}, height: {imageHeight}, _deps.Localizer);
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

            await Helper.ValidateUploadedFile(file, {{maxFileSize}}, new[] { {{joined}} }, _deps.Localizer);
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
            {{entityIdType}} id = Helper.GetObjectIdFromFileName<{{entityIdType}}>(file.FileName);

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

                if (Helper.IsOptimizableImage(file.ContentType))
                {
                    (byteArray, imageWidth, imageHeight) = await Helper.OptimizeUploadedImageWithDimensions(stream, _deps.Localizer);
                }
                else
                {
                    // SVG: no image decode — upload as-is; intrinsic size best-effort (0,0 when unknown)
                    (imageWidth, imageHeight) = Helper.GetSvgDimensions(stream);
                    byteArray = await Helper.ReadAllBytesAsync(stream);
                }

                if (!dryRun)
                {
                    string descriptiveName = id > 0 ? await GetBlobDescriptiveNameFor{{property.Name}}Of{{entity.Name}}(id) : string.Empty;

                    // Rasters were just transcoded to WebP — the key's extension + Content-Type follow the bytes.
                    string uploadFileName = Helper.AlignExtensionWithContent(file.FileName, byteArray, file.ContentType);

                    using (Stream updatedStream = new MemoryStream(byteArray))
                    {
                        imageUrl = await _s3PublicStorageService.UploadFileAsync(uploadFileName, {{ServiceBlobSaveGenerator.GetEditorImageKeyPrefixExpression(entity, property)}}, id.ToString(), updatedStream, descriptiveName);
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
