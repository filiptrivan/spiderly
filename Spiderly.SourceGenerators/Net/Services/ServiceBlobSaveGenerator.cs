using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the key prefixes of an entity's BLOBs, and the save's steps that move staged BLOBs
    /// under them and delete the BLOBs the entity no longer holds.
    /// </summary>
    internal static class ServiceBlobSaveGenerator
    {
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

        internal static List<string> GetNonActiveDeleteBlobMethods(SpiderlyClass entity)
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
                await _s3PublicStorageService.DeleteNonActiveEditorImages(active{{property.Name}}ImageUrls, {{GetEditorImageKeyPrefixExpression(entity, property)}}, poco.Id.ToString());
""");
            }

            return result;
        }
    }
}
