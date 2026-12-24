using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// The HTML blocks of the details page's properties: one block a property, as a flat grid or grouped into
    /// <c>[UISection]</c> sections. A control block is built here; a panel block comes from <see cref="NgDetailsPanelBlockGenerator"/>.
    /// </summary>
    internal static class NgDetailsPropertyBlockGenerator
    {
        internal static List<string> GetPropertyBlocks(
            List<SpiderlyProperty> properties,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses,
            bool isFromOrderedOneToMany
        )
        {
            List<string> result = new();

            SpiderlyClass customDTOClass = customDTOClasses.SingleOrDefault(x => SpiderlyNaming.IsGeneratedDTOName(x.Name, entity.Name, "DTO"));

            if (customDTOClass != null)
                properties.AddRange(customDTOClass.Properties);

            foreach (SpiderlyProperty property in NgDetailsProperties.GetOrderedPropertiesForUIBlocks(properties, entity, allEntities))
            {
                result.Add(GetSinglePropertyBlock(property, entity, allEntities, customDTOClasses, isFromOrderedOneToMany));
            }

            return result;
        }

        /// <summary>
        /// True when at least one property included in the details UI declares <c>[UISection]</c>.
        /// When false, the details page renders as a single flat grid for backward compatibility.
        /// </summary>
        internal static bool HasAnyUISection(
            List<SpiderlyProperty> properties,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses
        )
        {
            List<SpiderlyProperty> allProperties = NgDetailsProperties.WithCustomDTOProperties(properties, entity, customDTOClasses);

            return NgDetailsProperties.GetOrderedPropertiesForUIBlocks(allProperties, entity, allEntities).Any(x => GetUISectionName(x) != null);
        }

        /// <summary>
        /// Groups property blocks into sections (panels) for the details page. Returns one entry per
        /// section in first-appearance order; properties without <c>[UISection]</c> collapse into a single
        /// implicit headerless section (<c>null</c> key), positioned by the first such property's appearance.
        /// </summary>
        internal static List<DetailsFieldGroup> GetGroupedPropertyBlocks(
            List<SpiderlyProperty> properties,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses
        )
        {
            List<SpiderlyProperty> allProperties = NgDetailsProperties.WithCustomDTOProperties(properties, entity, customDTOClasses);

            List<DetailsFieldGroup> groups = new();

            foreach (SpiderlyProperty property in NgDetailsProperties.GetOrderedPropertiesForUIBlocks(allProperties, entity, allEntities))
            {
                string? groupKey = GetUISectionName(property);

                DetailsFieldGroup group = groups.FirstOrDefault(x => x.TranslationKey == groupKey);
                if (group == null)
                {
                    group = new DetailsFieldGroup { TranslationKey = groupKey };
                    groups.Add(group);
                }

                group.Blocks.Add(GetSinglePropertyBlock(property, entity, allEntities, customDTOClasses, isFromOrderedOneToMany: false));
            }

            return groups;
        }

        /// <summary>
        /// Builds the HTML block for a single property (normal control, ordered-one-to-many panel,
        /// or complex-many-to-many list panel). Shared by the flat-grid generator and the grouped generator.
        /// </summary>
        private static string GetSinglePropertyBlock(
            SpiderlyProperty property,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses,
            bool isFromOrderedOneToMany
        )
        {
            if (property.Attributes.Any(x => x.Name == "UIOrderedOneToMany"))
                return NgDetailsPanelBlockGenerator.GetOrderedOneToManyBlock(entity, property, allEntities, customDTOClasses, isFromOrderedOneToMany);

            if (property.HasComplexManyToManyListAttribute())
                return NgDetailsPanelBlockGenerator.GetComplexManyToManyListBlock(entity, property, allEntities, isFromOrderedOneToMany);

            string controlType = NgDetailsControlType.GetUIStringControlType(NgDetailsControlType.GetUIControlType(property));

            return $$"""
                    <div {{GetNgIfForPropertyBlock(property, isFromOrderedOneToMany)}} class="{{NgDetailsControlType.GetUIControlWidth(property, isFromOrderedOneToMany)}}">
                        <{{controlType}} {{NgDetailsControlAttributes.GetControlAttributes(property, entity, isFromOrderedOneToMany)}}></{{controlType}}>
                        <ng-content select="[below{{property.Name}}For{{entity.Name}}]"></ng-content>
                    </div>
""";
        }

        /// <summary>
        /// Reads the <c>[UISection("...")]</c> section name (used as a Transloco key) for a property,
        /// or <c>null</c> when the property is not assigned to a section.
        /// </summary>
        private static string? GetUISectionName(SpiderlyProperty property)
        {
            return property.Attributes.SingleOrDefault(x => x.Name == "UISection")?.Value;
        }

        private static string? GetNgIfForPropertyBlock(SpiderlyProperty property, bool isFromOrderedOneToMany)
        {
            if (isFromOrderedOneToMany)
                return null;

            // A readonly M2M table lists rows of an entity that cannot exist before the page's entity is saved,
            // so it stays hidden while the page is for a new entity (modelId 0).
            string condition = $"show{property.Name}For{property.EntityName}";
            if (property.HasComplexManyToManyReadonlyTableAttribute())
                condition += " && modelId > 0";

            return $"*ngIf=\"{condition}\"";
        }
    }
}
