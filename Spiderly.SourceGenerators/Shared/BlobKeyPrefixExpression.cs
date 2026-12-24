using Spiderly.SourceGenerators.Models;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// The C# expressions for the key prefix of a BLOB property, written into the generated save and
    /// upload members. Its twins are <see cref="BlobPropertyExtensions.GetEffectiveKeyPrefix"/> and
    /// <see cref="BlobKeyPrefixValidator"/>.
    /// </summary>
    internal static class BlobKeyPrefixExpression
    {
        /// <summary>
        /// The C# expression for the key prefix of a property's plain BLOB path. A custom
        /// <c>KeyPrefix</c> binds here only for a non-editor property — on an editor property the
        /// custom prefix belongs to the editor-image path (see
        /// <see cref="ForEditorImage"/>) and this vestigial path keeps the
        /// default, so the two effective prefixes stay disjoint. Defaults are composed from
        /// <c>nameof</c> so entity/property renames keep generated keys in step; the runtime
        /// twin of that composition is <c>BlobKeyConventions.DefaultKeyPrefix</c>.
        /// </summary>
        internal static string ForBlob(SpiderlyClass entity, SpiderlyProperty property)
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
        internal static string ForEditorImage(SpiderlyClass entity, SpiderlyProperty property)
        {
            string? customPrefix = property.GetBlobKeyPrefix();

            return customPrefix != null
                ? $"\"{customPrefix}\""
                : $"nameof({entity.Name}) + \"/\" + nameof({entity.Name}.{property.Name}) + \"Image\"";
        }
    }
}
