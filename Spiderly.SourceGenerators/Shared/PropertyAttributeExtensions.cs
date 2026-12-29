using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads the attributes a property, method or parameter carries.
    /// </summary>
    public static class PropertyAttributeExtensions
    {
        public static bool HasRequiredAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "Required");
        }

        /// <summary>
        /// Returns true when a navigation or FK scalar should be treated as non-nullable in the
        /// generated model — either the user wrote <c>[Required]</c>, or the navigation is on an
        /// M2M junction where <c>[M2MWithMany]</c> is an implicit "required" signal (a junction
        /// row without both sides is meaningless, and Spiderly's M2M template never emits
        /// <c>[Required]</c> on these, so callers must not gate on <c>HasRequiredAttribute</c> alone).
        /// </summary>
        public static bool IsEffectivelyRequired(this SpiderlyProperty property)
        {
            return property.HasRequiredAttribute() || property.HasM2MWithManyAttribute();
        }

        public static bool HasUIOrderedOneToManyAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIOrderedOneToMany");
        }

        public static bool HasSimpleManyToManyTableLazyLoadAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "SimpleManyToManyTableLazyLoad");
        }

        public static bool HasComplexManyToManyReadonlyTableAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "ComplexManyToManyReadonlyTable");
        }

        public static bool HasComplexManyToManyListAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "ComplexManyToManyList");
        }

        public static bool HasM2MWithManyAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "M2MWithMany");
        }

        public static bool HasWithManyAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "WithMany");
        }

        /// <summary>True when the property carries [WithOne] — i.e. it is the dependent side of a one-to-one.</summary>
        public static bool HasWithOneAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "WithOne");
        }

        /// <summary>
        /// The inverse-nav name from [WithOne("...")], or null for a unidirectional 1-1.
        /// Mirrors <see cref="WithMany"/>'s reading of the [WithMany] ctor argument.
        /// </summary>
        public static string? GetWithOneInverseName(this SpiderlyProperty property)
        {
            return property.Attributes.Where(x => x.Name == "WithOne").Select(x => x.Value).SingleOrDefault();
        }

        public static bool HasGenerateCommaSeparatedDisplayNameAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "GenerateCommaSeparatedDisplayName");
        }

        public static bool HasIncludeInDTOAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "IncludeInDTO");
        }

        public static bool HasExcludeServiceMethodsFromGenerationAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "ExcludeServiceMethodsFromGeneration");
        }

        public static bool HasFromFormAttribute(this SpiderParameter parameter)
        {
            return parameter.Attributes.Any(x => x.Name == "FromForm");
        }

        public static bool HasUIDoNotGenerateAttribute(this SpiderlyMethod method)
        {
            return method.Attributes.Any(x => x.Name == "UIDoNotGenerate");
        }

        public static bool HasUIDoNotGenerateAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "UIDoNotGenerate");
        }

        /// <summary>
        /// True for a property only backend code writes: <c>[ReadOnly]</c>, and <c>[SystemColumn]</c>,
        /// whose save keeps <c>Version</c>. A form that held a marked value from before a system write
        /// would write the old value back with no conflict, so the generated write path closes for both.
        /// <para>
        /// A navigation and its explicit foreign key are one column, so a mark on either half holds for both.
        /// </para>
        /// </summary>
        /// <param name="property">The property of an entity, or of a DTO.</param>
        /// <param name="entity">The entity that holds the column, or null for a DTO of no entity, which has no links.</param>
        public static bool IsServerOwned(this SpiderlyProperty property, SpiderlyClass? entity)
        {
            if (HasServerOwnedMark(property))
                return true;

            if (entity == null)
                return false;

            string? explicitForeignKeyName = property.ResolveExplicitForeignKeyName(entity);

            return entity.Properties.Any(other => HasServerOwnedMark(other) &&
                (other.Name == explicitForeignKeyName || other.ResolveExplicitForeignKeyName(entity) == property.Name));
        }

        private static bool HasServerOwnedMark(SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name is "ReadOnly" or "SystemColumn");
        }

        public static bool HasForeignKeyAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "ForeignKey");
        }

        public static string? GetForeignKeyAttributeValue(this SpiderlyProperty property)
        {
            return property.Attributes.Where(x => x.Name == "ForeignKey").Select(x => x.Value).SingleOrDefault();
        }

        public static string? GetDecimalScale(this SpiderlyProperty property)
        {
            SpiderlyAttribute precissionAttribute = property.Attributes.Where(x => x.Name == "Precision").SingleOrDefault();

            if (precissionAttribute == null)
                return null;

            // [Precision] (Microsoft.EntityFrameworkCore.PrecisionAttribute) ctor requires a precision
            // arg, so Value is always populated when the attribute is present.
            return precissionAttribute.Value!.Split(',').Last();
        }

        /// <summary>
        /// The target collection name from [WithMany("...")], or null when the navigation carries no
        /// [WithMany] attribute (e.g. it isn't a many-to-one, or the author forgot it — see SPIDERLY015).
        /// </summary>
        public static string? WithMany(this SpiderlyProperty property)
        {
            return property.Attributes.Where(x => x.Name == "WithMany").Select(x => x.Value).SingleOrDefault();
        }

        /// <summary>
        /// True when the property carries <c>[ExcludeFromDTO]</c>. Narrow attribute check only —
        /// use this (NOT <see cref="DTOShapeExtensions.ShouldSkipPropertyInDTO"/>) when filtering the SaveBody /
        /// MainUIForm collection loops, where <see cref="DTOShapeExtensions.ShouldSkipPropertyInDTO"/> would wrongly
        /// drop every ordered-one-to-many / many-to-many property (they are one-to-many types
        /// without <c>[GenerateCommaSeparatedDisplayName]</c>/<c>[IncludeInDTO]</c>).
        /// </summary>
        public static bool HasExcludeFromDTOAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "ExcludeFromDTO");
        }

        public static List<UITableColumn> GetUITableColumns(this SpiderlyProperty property)
        {
            List<UITableColumn> result = new List<UITableColumn>();

            foreach (SpiderlyAttribute attribute in property.Attributes)
            {
                if (attribute.Name == "UITableColumn")
                {
                    // [UITableColumn] ctor requires a non-optional 'field' arg, so Value is always populated here.
                    List<string> attributeValues = attribute.Value!.Split(',').Select(v => v.Trim()).ToList();
                    string field = attributeValues[0];
                    string? translationKey = attributeValues.Count > 1 ? attributeValues[1] : null;

                    result.Add(new UITableColumn
                    {
                        Field = field,
                        TranslationKey = translationKey ?? field.Replace("DisplayName", ""),
                    });
                }
            }

            return result;
        }
    }
}
