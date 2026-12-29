using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Decides which entities get a details page, and which properties it renders.
    /// </summary>
    public static class DetailsUIExtensions
    {
        /// <summary>
        /// True when this entity gets a generated base-details component. The component emitter
        /// (<c>NgBaseDetailsGenerator</c>) and anything that imports/binds into that component (e.g. the enum-helper
        /// import emitter) must agree on this set, so the filter lives here as a single source of truth rather than
        /// being copy-pasted — a drift between the two silently ships a missing or unused import.
        /// </summary>
        public static bool GeneratesDetailsComponent(this SpiderlyClass entity)
        {
            return entity.HasUIDoNotGenerateAttribute() == false
                && entity.IsReadonlyObject() == false
                && entity.IsManyToMany() == false;
        }

        /// <summary>
        /// Single source of truth for "does this property render in the details UI?".
        /// Every details-UI sub-generator (field blocks, option vars, search methods, table
        /// cols/vars, ordered-one-to-many and complex-many-to-many panels) must gate on this so
        /// inclusion is decided once and dangling references become structurally impossible.
        /// Property-scoped only — it does NOT decide whether the entity gets a page at all
        /// (that is the class-level <see cref="SpiderlyClassExtensions.HasUIDoNotGenerateAttribute(SpiderlyClass)"/> switch).
        /// </summary>
        public static bool IsIncludedInDetailsUi(this SpiderlyProperty property, SpiderlyClass entity)
        {
            if (property.Name == "Version" ||
                property.Name == "Id" ||
                property.Name == "CreatedAt" ||
                property.Name == "ModifiedAt")
                return false;

            bool isRenderableShape =
                property.Type.IsEnumerable() == false ||
                property.HasUIOrderedOneToManyAttribute() ||
                property.IsMultiSelectControlType() ||
                property.IsMultiAutocompleteControlType() ||
                property.HasSimpleManyToManyTableLazyLoadAttribute() ||
                property.HasComplexManyToManyReadonlyTableAttribute() ||
                property.HasComplexManyToManyListAttribute();

            if (isRenderableShape == false)
                return false;

            if (property.HasUIDoNotGenerateAttribute())
                return false;

            // A server-owned property (IsServerOwned): its write path is closed (mapper .Ignore + no validation),
            // so an editable control would silently discard the admin's input. Drop the control. The
            // value still reaches the admin via the read DTO (list view / API). Rendering it as a
            // disabled read-only control instead is a deferred UX follow-up (spiderly#337).
            if (property.IsServerOwned(entity))
                return false;

            // [ExcludeFromDTO] removes the backing SaveBody/MainUIForm DTO field (see
            // GetSaveBodyDTOProperties / GetMainUIFormDTOProperties), so the control has nothing to
            // bind to — keep the UI gate in lockstep with the DTO gate or the generated Angular
            // dangles on getControl('selected{P}Ids') / controls.selected{P}Ids.setValue(...).
            if (property.HasExcludeFromDTOAttribute())
                return false;

            if (entity.GetPairedForeignKeyNames().Contains(property.Name))
                return false;

            return true;
        }

        public static List<SpiderlyProperty> GetOrderedOneToManyProperties(this SpiderlyClass entity)
        {
            return entity.Properties.Where(x => x.IsIncludedInDetailsUi(entity) && x.HasUIOrderedOneToManyAttribute()).ToList();
        }

        public static List<SpiderlyProperty> GetComplexManyToManyListProperties(this SpiderlyClass entity)
        {
            return entity.Properties.Where(x => x.IsIncludedInDetailsUi(entity) && x.HasComplexManyToManyListAttribute()).ToList();
        }
    }
}
