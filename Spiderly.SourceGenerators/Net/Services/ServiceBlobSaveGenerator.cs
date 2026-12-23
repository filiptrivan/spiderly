using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the save's BLOB steps: it moves staged BLOBs under their key prefix, and it deletes the
    /// BLOBs the entity no longer holds.
    /// </summary>
    internal static class ServiceBlobSaveGenerator
    {
        internal static List<string> GetNonActiveDeleteBlobMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> blobProperies = Helpers.GetBlobProperties(entity.Properties);

            foreach (SpiderlyProperty property in blobProperies)
            {
                if (property.HasRetainReplacedBlobsAttribute())
                    continue;

                result.Add($$"""
                await {{ServicesGenerator.GetFileManagerServiceField(property)}}.DeleteNonActiveBlobs(dto.{{property.Name}}, {{BlobKeyPrefixExpression.ForBlob(entity, property)}}, poco.Id.ToString());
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
        internal static List<string> GetMoveStagedBlobMethods(SpiderlyClass entity)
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

        internal static List<string> GetNonActiveDeleteEditorImageMethods(SpiderlyClass entity)
        {
            List<string> result = new();

            List<SpiderlyProperty> editorProperties = Helpers.GetEditorImageProperties(entity.Properties);

            foreach (SpiderlyProperty property in editorProperties)
            {
                if (property.HasRetainReplacedBlobsAttribute())
                    continue;

                result.Add($$"""
                List<string> active{{property.Name}}ImageUrls = Helper.ExtractImageUrlsFromHtml(dto.{{property.Name}});
                await _s3PublicStorageService.DeleteNonActiveEditorImages(active{{property.Name}}ImageUrls, {{BlobKeyPrefixExpression.ForEditorImage(entity, property)}}, poco.Id.ToString());
""");
            }

            return result;
        }
    }
}
