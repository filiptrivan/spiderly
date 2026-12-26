using Spiderly.SourceGenerators.Models;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Decides the shape of an entity's DTO: its base type, which properties it skips and which columns are nullable.
    /// </summary>
    public static class DTOShapeExtensions
    {
        public static string? GetDTOBaseType(this SpiderlyClass c)
        {
            string? baseClass = c.BaseType;
            if (baseClass == null)
                return null;
            else if (baseClass.Contains("<"))
                return baseClass.Replace("<", "DTO<");
            else
                return $"{baseClass}DTO";
        }

        /// <summary>
        /// Whether the DTO column derived from this entity property is a <c>Nullable&lt;T&gt;</c> — i.e.
        /// whether generated code must unwrap it with <c>.Value</c> before assigning to the entity.
        /// <para>
        /// Reads the answer from <see cref="SpiderlyClassFactory.GetFormatedDTOPropertyType"/>, the mapping
        /// that decides the column's type, so an emitter cannot disagree with it. Inferring the column's
        /// shape from the entity property's own type instead is what broke when DTO nullability started
        /// keying off <c>[Required]</c>: an emitter's guess and the mapping's answer drifted apart.
        /// </para>
        /// </summary>
        public static bool IsDTOColumnNullable(this SpiderlyProperty entityProperty)
        {
            return SpiderlyClassFactory
                .GetFormatedDTOPropertyType(entityProperty.Type.Raw)
                .EndsWith("?");
        }

        public static bool ShouldSkipPropertyInDTO(this SpiderlyProperty property)
        {
            if (property.HasExcludeFromDTOAttribute() || (
                property.Type.IsOneToManyType() &&
                !property.HasGenerateCommaSeparatedDisplayNameAttribute() &&
                !property.HasIncludeInDTOAttribute()
            ))
            {
                return true;
            }

            return false;
        }
    }
}
