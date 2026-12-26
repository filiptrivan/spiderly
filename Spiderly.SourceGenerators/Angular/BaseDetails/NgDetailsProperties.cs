using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// Which properties the details page shows, and in which order. The block, variable, data and
    /// import generators all read the properties from here, so they agree on the same set.
    /// </summary>
    internal static class NgDetailsProperties
    {
        /// <summary>
        /// A new list of <paramref name="properties"/>, followed by the properties of the entity's custom DTO, when it has one.
        /// </summary>
        internal static List<SpiderlyProperty> WithCustomDTOProperties(
            IEnumerable<SpiderlyProperty> properties,
            SpiderlyClass entity,
            List<SpiderlyClass> customDTOClasses
        )
        {
            List<SpiderlyProperty> result = properties.ToList();
            SpiderlyClass customDTOClass = customDTOClasses.SingleOrDefault(x => SpiderlyNaming.IsGeneratedDTOName(x.Name, entity.Name, "DTO"));
            if (customDTOClass != null)
                result.AddRange(customDTOClass.Properties);

            return result;
        }

        internal static List<SpiderlyProperty> GetOrderedPropertiesForUIBlocks(List<SpiderlyProperty> properties, SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            List<SpiderlyProperty> orderedProperties = properties
                // The principal side of a 1-1 is a bare M2O-shaped nav that would otherwise render as an
                // Autocomplete bound to a {Nav}Id control the DTO never carries. Excluded here (and in
                // GetAllPropertiesWithContext) — the only two chokepoints that emit bare reference navs.
                .Where(x => x.IsIncludedInDetailsUi(entity) && !x.IsOneToOnePrincipalInverse(entity, allEntities))
                .OrderBy(x =>
                    x.IsBlob() ? 0 :
                    x.Attributes.Any(attr => attr.Value == UIControlTypeCodes.TextArea.ToString()) ? 2 :
                    x.Attributes.Any(attr => attr.Value == UIControlTypeCodes.Editor.ToString()) ? 3 :
                    x.Attributes.Any(attr => attr.Value == UIControlTypeCodes.Markdown.ToString()) ? 3 :
                    x.Attributes.Any(attr => attr.Name == "UIOrderedOneToMany") ? 4 :
                    x.Attributes.Any(attr => attr.Name == "SimpleManyToManyTableLazyLoad") ? 5 :
                    x.Attributes.Any(attr => attr.Name == "ComplexManyToManyList") ? 6
                    : 1)
                .ToList();

            return orderedProperties;
        }

        internal static List<PropertyWithContext> GetAllPropertiesWithContext(
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses
        )
        {
            List<PropertyWithContext> result = new();

            List<SpiderlyProperty> properties = WithCustomDTOProperties(entity.Properties, entity, customDTOClasses);

            List<SpiderlyProperty> orderedProperties = GetOrderedPropertiesForUIBlocks(properties, entity, allEntities);

            foreach (SpiderlyProperty property in orderedProperties)
            {
                if (property.HasUIOrderedOneToManyAttribute())
                {
                    result.Add(new PropertyWithContext
                    {
                        Property = property,
                        Entity = entity,
                        FormControlName = null // an ordered-O2M entry carries no control name
                    });

                    SpiderlyClass nestedEntity = allEntities.SingleOrDefault(
                        x => x.Name == Helpers.ExtractTypeFromGenericType(property.Type)
                    );
                    result.AddRange(GetAllPropertiesWithContext(nestedEntity, allEntities, customDTOClasses));

                    continue;
                }

                if (property.HasComplexManyToManyListAttribute())
                {
                    result.Add(new PropertyWithContext
                    {
                        Property = property,
                        Entity = entity,
                        FormControlName = null // a complex-M2M-list entry carries no control name
                    });

                    continue;
                }

                UIControlTypeCodes controlType = NgDetailsControlType.GetUIControlType(property);
                string? formControlName = controlType == UIControlTypeCodes.Table
                    ? null
                    : NgDetailsControlType.GetFormControlName(property);

                result.Add(new PropertyWithContext
                {
                    Property = property,
                    Entity = entity,
                    FormControlName = formControlName
                });
            }

            return result;
        }

        /// <summary>
        /// The properties of <paramref name="entity"/> (including flattened nested ones) that render as an
        /// <b>enum</b> dropdown — i.e. <c>IsEnum</c> and resolving to <see cref="UIControlTypeCodes.Dropdown"/>.
        /// These get an <c>optionsFor{Entity}</c> variable but, unlike FK dropdowns, no backend list endpoint;
        /// their options are populated client-side from the generated TS enum. Single source of truth shared by
        /// the option-population emitter and the enum-helper import emitter so the two can't drift.
        /// </summary>
        internal static List<PropertyWithContext> GetEnumDropdownContexts(SpiderlyClass entity, List<SpiderlyClass> entities, List<SpiderlyClass> customDTOClasses)
        {
            return GetAllPropertiesWithContext(entity, entities, customDTOClasses)
                .Where(x => x.FormControlName != null
                         && x.Property.IsEnum
                         && NgDetailsControlType.GetUIControlType(x.Property) == UIControlTypeCodes.Dropdown)
                .ToList();
        }
    }
}
