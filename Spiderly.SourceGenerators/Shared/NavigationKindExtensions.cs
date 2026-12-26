using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Decides a navigation property's relationship kind: many-to-one, one-to-one dependent or principal inverse.
    /// </summary>
    public static class NavigationKindExtensions
    {
        /// <summary>
        /// Enum-aware overload. A property whose type is a <c>[SpiderlyEnum]</c>-decorated enum is a scalar value,
        /// not a navigation target — short-circuit M2O classification before falling through to the string-based check.
        /// Generators that have a <see cref="SpiderlyProperty"/> in scope should prefer this overload.
        /// </summary>
        public static bool IsManyToOneType(this SpiderlyProperty property)
        {
            if (property.IsEnum)
                return false;

            if (property.HasWithOneAttribute()) // one-to-one dependent is NOT many-to-one
                return false;

            if (property.IsOneToOnePrincipalInverseNav) // one-to-one principal inverse owns no FK — not many-to-one
                return false;

            return property.Type.Raw.IsManyToOneType();
        }

        /// <summary>
        /// True when the property is the dependent side of a one-to-one: a single reference nav (not enum,
        /// not base type, not collection) carrying [WithOne].
        /// </summary>
        public static bool IsOneToOneType(this SpiderlyProperty property)
        {
            if (property.HasWithOneAttribute() == false)
                return false;

            if (property.IsEnum)
                return false;

            return property.Type.Raw.IsManyToOneType(); // string overload: not enumerable, not base type
        }

        /// <summary>
        /// True for an FK-bearing reference navigation that flattens to <c>{Nav}Id</c> + <c>{Nav}DisplayName</c>
        /// and is treated like a many-to-one across the generators — DTO column, Mapster mapping, save
        /// hydration, FK type/nullability validation, the autocomplete control + endpoint, and cascade
        /// teardown. That is: a genuine many-to-one nav, or the dependent (<c>[WithOne]</c>) side of a
        /// one-to-one. The principal inverse is excluded for free — <see cref="IsManyToOneType(SpiderlyProperty)"/>
        /// returns false for it (via <c>IsOneToOnePrincipalInverseNav</c>) and it carries no <c>[WithOne]</c>.
        /// Use this instead of repeating <c>IsManyToOneType() || IsOneToOneType()</c> so a new call site
        /// can't silently forget the one-to-one dependent.
        /// </summary>
        public static bool IsForeignKeyReferenceNav(this SpiderlyProperty property)
            => property.IsManyToOneType() || property.IsOneToOneType();

        /// <summary>
        /// True when this bare reference nav is the principal-side inverse of a one-to-one — i.e. its target
        /// entity declares a [WithOne] nav pointing back at <paramref name="declaringEntity"/> with this
        /// property as its named inverse. Requires the full entity list (cross-entity). Distinguishes a valid
        /// 1-1 principal inverse from a genuine many-to-one that merely forgot [WithMany].
        /// </summary>
        public static bool IsOneToOnePrincipalInverse(this SpiderlyProperty nav, SpiderlyClass declaringEntity, List<SpiderlyClass> allEntities)
        {
            if (nav.HasWithManyAttribute() || nav.HasWithOneAttribute())
                return false; // dependent side or a real M2O — not a principal inverse

            SpiderlyClass target = allEntities.FirstOrDefault(c => c.Name == nav.Type.Name);
            if (target == null)
                return false;

            return target.Properties.Any(d =>
                d.HasWithOneAttribute()
                && d.Type.Name == declaringEntity.Name
                && d.GetWithOneInverseName() == nav.Name);
        }

        public static SpiderlyProperty GetManyToOnePropertyWithManyAttribute(this SpiderlyClass entity, string manyToOneType, string withMany)
        {
            return entity.Properties.SingleOrDefault(x => x.Type.Name == manyToOneType && x.WithMany() == withMany);
        }
    }
}
