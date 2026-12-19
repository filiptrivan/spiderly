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
        internal static string GetSaveMethods(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            return $$"""
{{GetSaveControllerMethod(entity)}}

{{string.Join("\n\n", GetUploadBlobControllerMethods(entity, allEntities))}}

{{string.Join("\n\n", GetUploadEditorImageControllerMethods(entity, allEntities))}}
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

        private static List<string> GetUploadBlobControllerMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                result.Add($$"""
        // FT: You can't upload and delete on every request because you can delete the old image for the user when he refreshes the page
        /// <summary>
        /// Uploads a {{property.Name}} file for {{entity.Name}}. With <c>?dryRun=true</c> it checks the file and
        /// stores nothing: 200 with an empty body, or 422 with the refusal at <c>/file</c>.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        [EnableRateLimiting(SpiderlyRateLimitPolicies.BlobUpload)]{{GetUploadRequestSizeLimitAttribute(property)}}
        public virtual async Task<string> Upload{{property.Name}}For{{entity.Name}}([FromForm] IFormFile file, [FromQuery] bool dryRun = false) // FT: It doesn't work without interface
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Upload{{property.Name}}For{{entity.Name}}(file, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, dryRun);
        }
"""
);
            }

            return result;
        }

        private static List<string> GetUploadEditorImageControllerMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                result.Add($$"""
        /// <summary>
        /// Uploads a {{property.Name}} image for {{entity.Name}}. With <c>?dryRun=true</c> it checks and measures the
        /// image and stores nothing: 200 with an empty URL, or 422 with the refusal at <c>/file</c>.
        /// </summary>
        [HttpPost]
        [AuthGuard]
        [EnableRateLimiting(SpiderlyRateLimitPolicies.BlobUpload)]{{GetUploadRequestSizeLimitAttribute(property)}}
        public virtual async Task<EditorImageUploadResultDTO> Upload{{property.Name}}ImageFor{{entity.Name}}([FromForm] IFormFile file, [FromQuery] bool dryRun = false)
        {
            return await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Upload{{property.Name}}ImageFor{{entity.Name}}(file, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, {{Helpers.GetShouldAuthorizeEntityString(entity)}}, dryRun);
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
