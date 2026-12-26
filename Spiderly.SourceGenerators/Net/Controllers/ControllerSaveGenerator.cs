using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the save and upload actions of one entity's base controller.
    /// </summary>
    internal static class ControllerSaveGenerator
    {
        internal static string GetSaveMethods(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            return $$"""
{{GetSaveControllerMethod(entity)}}

{{string.Join("\n\n", GetUploadBlobControllerMethods(entity, nullableContext))}}

{{string.Join("\n\n", GetUploadEditorImageControllerMethods(entity, nullableContext))}}
""";
        }

        private static string? GetSaveControllerMethod(SpiderlyClass entity)
        {
            if (entity.IsReadonlyObject())
                return null;

            string shouldAuthorize = Helpers.GetShouldAuthorizeEntityString(entity);

            return $$"""
        /// <summary>
        /// Creates or updates a {{entity.Name}}. A refusal answers 422 validation_failed, with each error
        /// under a JSON Pointer into the body. With <paramref name="dryRun"/>, it checks the body as a save
        /// does and writes nothing. A valid dry run answers 204 with no body, because the form that a save
        /// returns is built from the saved rows.
        /// </summary>
        [HttpPut]
        [AuthGuard]
        public virtual async Task<ActionResult<{{entity.Name}}MainUIFormDTO>> Save{{entity.Name}}({{entity.Name}}SaveBodyDTO saveBodyDTO, [FromQuery] bool dryRun = false)
        {
            var service = _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>();

            if (dryRun)
            {
                await service.DryRunSave{{entity.Name}}Async(saveBodyDTO, {{shouldAuthorize}}, {{shouldAuthorize}});
                return NoContent();
            }

            return await service.Save{{entity.Name}}AndReturnMainUIFormDTO(saveBodyDTO, {{shouldAuthorize}}, {{shouldAuthorize}});
        }
""";
        }

        private static List<string> GetUploadBlobControllerMethods(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                result.Add($$"""
        /// <summary>
        /// Uploads a {{property.Name}} file for {{entity.Name}} and answers <c>{ url, width, height }</c>. The form's
        /// <c>name</c> field, such as the row's display name, makes the address readable. With <c>?dryRun=true</c> it
        /// checks the file and puts nothing: 200 with the address a real upload gets, or 422 with the refusal at
        /// <c>/file</c>.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        [EnableRateLimiting(SpiderlyRateLimitPolicies.BlobUpload)]{{GetUploadRequestSizeLimitAttribute(property)}}
        public virtual async Task<UploadedFileDTO> Upload{{property.Name}}For{{entity.Name}}([FromForm] IFormFile file, [FromForm] string{{nullableContext.NullableSuffix()}} name = null, [FromQuery] bool dryRun = false)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Upload{{property.Name}}For{{entity.Name}}(file, name, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, dryRun);
        }
"""
);
            }

            return result;
        }

        private static List<string> GetUploadEditorImageControllerMethods(SpiderlyClass entity, NullableContextOptions nullableContext)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                result.Add($$"""
        /// <summary>
        /// Uploads a {{property.Name}} image for {{entity.Name}} and answers <c>{ url, width, height }</c>. The form's
        /// <c>name</c> field makes the address readable. With <c>?dryRun=true</c> it checks and measures the image and
        /// puts nothing: 200 with the address a real upload gets, or 422 with the refusal at <c>/file</c>.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        [EnableRateLimiting(SpiderlyRateLimitPolicies.BlobUpload)]{{GetUploadRequestSizeLimitAttribute(property)}}
        public virtual async Task<UploadedFileDTO> Upload{{property.Name}}ImageFor{{entity.Name}}([FromForm] IFormFile file, [FromForm] string{{nullableContext.NullableSuffix()}} name = null, [FromQuery] bool dryRun = false)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Upload{{property.Name}}ImageFor{{entity.Name}}(file, name, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, dryRun);
        }
""");
            }

            return result;
        }

        private static string GetUploadRequestSizeLimitAttribute(SpiderlyProperty property)
        {
            int maxFileSize = property.GetMaxFileSize();
            if (maxFileSize == 0)
                return string.Empty;

            const long multipartOverheadBytes = 1_048_576;
            long requestSizeLimit = maxFileSize + multipartOverheadBytes;
            return FormattableString.Invariant($"\n        [RequestSizeLimit({requestSizeLimit})]");
        }

    }
}
