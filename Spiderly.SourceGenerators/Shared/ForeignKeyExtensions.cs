using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Resolves the foreign key behind a navigation, and the expressions generated code reads it with.
    /// </summary>
    public static class ForeignKeyExtensions
    {
        /// <summary>
        /// Resolves the explicit foreign key scalar property paired with a many-to-one navigation,
        /// or returns null when the navigation uses the shadow FK pattern.
        ///
        /// Priority:
        /// 1. [ForeignKey(nameof(X))] on the navigation → X
        /// 2. [ForeignKey(nameof(Nav))] on a scalar property → that scalar's name
        /// 3. Convention: scalar property named "{NavName}Id" with a base data type → its name
        /// 4. None of the above → null (shadow FK — legacy Spiderly behavior)
        /// </summary>
        /// <example>
        /// public long? ParentCategoryId { get; set; }
        /// [ForeignKey(nameof(ParentCategoryId))]
        /// public virtual Category ParentCategory { get; set; }
        /// // ResolveExplicitForeignKeyName(ParentCategory) => "ParentCategoryId"
        /// </example>
        public static string? ResolveExplicitForeignKeyName(this SpiderlyProperty navigation, SpiderlyClass entity)
        {
            // FK resolution is identical for many-to-one and one-to-one ([WithOne]) navigations
            // ([ForeignKey] → scalar [ForeignKey] → {Nav}Id convention). Since [WithOne] navs are
            // deliberately not many-to-one, accept either to resolve their FK as well.
            if (navigation.IsManyToOneType() == false && navigation.IsOneToOneType() == false)
                return null;

            string? fkFromNavAttribute = navigation.GetForeignKeyAttributeValue();
            if (fkFromNavAttribute != null && entity.Properties.Any(p => p.Name == fkFromNavAttribute))
                return fkFromNavAttribute;

            SpiderlyProperty scalarWithFkAttribute = entity.Properties
                .FirstOrDefault(p => p.Type.IsBaseDataType() && p.GetForeignKeyAttributeValue() == navigation.Name);

            if (scalarWithFkAttribute != null)
                return scalarWithFkAttribute.Name;

            string conventionName = $"{navigation.Name}Id";
            SpiderlyProperty conventionMatch = entity.Properties
                .FirstOrDefault(p => p.Name == conventionName && p.Type.IsBaseDataType());

            if (conventionMatch != null)
                return conventionMatch.Name;

            return null;
        }

        /// <summary>
        /// Returns explicit foreign keys to hide in the details UI for many-to-one and one-to-one navigations.
        /// </summary>
        public static HashSet<string> GetPairedForeignKeyNames(this SpiderlyClass entity)
        {
            HashSet<string> result = new();

            foreach (SpiderlyProperty nav in entity.Properties)
            {
                if (!nav.HasWithManyAttribute() && !nav.HasWithOneAttribute())
                    continue;

                string? fkName = nav.ResolveExplicitForeignKeyName(entity);
                if (fkName != null)
                    result.Add(fkName);
            }

            return result;
        }

        /// <summary>
        /// Returns the LINQ expression fragment used to read a FK value inside an IQueryable.
        /// Avoids the `{param}.Nav.Id` shape because EF Core still emits a JOIN when it sees
        /// `nav.Id` access — unresolved since 2019 (https://github.com/dotnet/efcore/issues/15826).
        ///
        /// - Explicit FK declared → `{param}.FkName`
        /// - Shadow fallback → `EF.Property&lt;{idType}&gt;({param}, "{Nav}Id")`
        ///
        /// The generic type is non-nullable to match the original `{param}.Nav.Id` semantics
        /// (so `List&lt;long&gt;.Contains(...)` overload resolution stays intact). Nullable-FK
        /// filter semantics are preserved because EF translates this to a column predicate —
        /// the generic annotation is compile-time only; SQL `WHERE col = @id` returns false
        /// for null cells without materializing.
        ///
        /// Generated code that uses the shadow branch must `using Microsoft.EntityFrameworkCore;`.
        /// </summary>
        public static string GetForeignKeyAccessExpression(
            this SpiderlyProperty navigation,
            SpiderlyClass entity,
            List<SpiderlyClass> entities,
            string parameterName = "x")
        {
            string? fkName = navigation.ResolveExplicitForeignKeyName(entity);
            if (fkName != null)
            {
                // A nullable explicit FK (long?) breaks List<long>.Contains(...) overload resolution in the
                // cascade walker; .Value keeps it long. EF still translates .Value to a column predicate —
                // NULL cells return false, so rows with no parent are correctly excluded — mirroring the
                // non-nullable generic on the shadow branch below. Optional-1-1 + [CascadeDelete] is the
                // first case to declare a nullable cascade FK (M2O [CascadeDelete] FKs are always required).
                // `!` before .Value for the same reason the comment above gives: this only ever appears inside
                // an EF-translated Where, where the nullable column is a predicate rather than a dereference.
                // Without it the emitted code raises CS8629 in the consumer's build.
                SpiderlyProperty fkProperty = entity.Properties.FirstOrDefault(p => p.Name == fkName);
                return fkProperty?.Type.IsNullable == true
                    ? $"{parameterName}.{$"{fkName}.Value".AsNullForgivingProjection()}"
                    : $"{parameterName}.{fkName}";
            }

            SpiderlyClass target = entities.FirstOrDefault(c => c.Name == navigation.Type.Name);
            string idType = target != null ? target.GetIdType(entities) : "long";
            return $"EF.Property<{idType}>({parameterName}, \"{navigation.Name}Id\")";
        }

        /// <summary>
        /// The name of the DTO property carrying this navigation's foreign key: the explicit
        /// <c>[ForeignKey]</c> scalar when there is one, otherwise the <c>{Nav}Id</c> convention.
        /// <para>
        /// One accessor because callers that derive it separately DRIFT: the save emitter's guard read
        /// <c>{Nav}Id</c> while the access expression beside it resolved the real name, so a
        /// <c>[ForeignKey]</c>-renamed scalar emitted a reference to a DTO member that does not exist
        /// (CS1061). Anything needing this name must call here rather than repeat the <c>??</c>.
        /// </para>
        /// </summary>
        public static string ResolveDTOForeignKeyName(this SpiderlyProperty navigation, SpiderlyClass entity)
            => navigation.ResolveExplicitForeignKeyName(entity) ?? $"{navigation.Name}Id";

        /// <summary>
        /// How generated code reads a navigation's foreign key off a DTO, as a plain <c>{IdType}</c>
        /// either way.
        /// <para>
        /// Mirrors the branch in <see cref="SpiderlyClassFactory.GetDTOColumns"/>. With no explicit FK, the
        /// synthesized <c>{Nav}Id</c> column follows the NAVIGATION's requiredness. With an explicit FK
        /// scalar on the entity, no <c>{Nav}Id</c> is synthesized — the scalar flows through the scalar
        /// branch under ITS OWN requiredness, which routinely differs: the <c>spiderly init</c> template's
        /// <c>UserExternalLogin</c> declares a bare <c>long UserId</c> beside a <c>[Required]</c> nav, and
        /// every <c>[M2MWithMany]</c> junction does the same. Asking the wrong one is a CS1061 one way and
        /// a CS1503 the other, so it is resolved here once.
        /// </para>
        /// </summary>

        public static string GetDTOForeignKeyAccessExpression(
            this SpiderlyProperty navigation,
            SpiderlyClass entity,
            string idType,
            string dtoExpression)
        {
            string? explicitFkName = navigation.ResolveExplicitForeignKeyName(entity);

            SpiderlyProperty? fkProperty = explicitFkName == null
                ? null
                : entity.Properties.FirstOrDefault(p => p.Name == explicitFkName);

            string column = $"{dtoExpression}.{navigation.ResolveDTOForeignKeyName(entity)}";

            // Both branches ASK the mapping for the column's type rather than inferring it from the
            // navigation or the entity — that inference is what produced a CS1061 and a CS1503 in turn.
            bool nullable = fkProperty != null
                ? fkProperty.IsDTOColumnNullable()
                : SpiderlyClassFactory.GetFormatedDTOPropertyType(idType).EndsWith("?");

            // Null-forgiving, not a bare .Value — see GetForeignKeyAccessExpression above, which emits the
            // same form for the same reason. Presence is established by the caller: either an `if (dto.FkId
            // > 0)` guard, or (on the ComplexManyToManyList path, which has none) the FluentValidation rule
            // generated for the junction's [M2MWithMany] navs. If that rule ever stops being emitted, the `!`
            // turns a compiler warning into a runtime InvalidOperationException inside generated code.
            return nullable ? $"{column}!.Value" : column;
        }
    }
}
