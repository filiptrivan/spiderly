using Spiderly.SourceGenerators.Models;
using System.Collections.Immutable;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Sorts a C# type name (a string or a parsed <see cref="SpiderlyTypeRef"/>) into scalar, enum, collection or reference.
    /// </summary>
    public static class TypeNameExtensions
    {
        /// <summary>
        /// User -> true
        /// string -> false
        /// List<User> -> false
        /// </summary>
        public static bool IsManyToOneType(this string type)
        {
            if (type.IsEnumerable())
                return false;

            if (type.IsBaseDataType())
                return false;

            return true;
        }

        // ----- SpiderlyTypeRef overloads of the type-classification checks -----
        // Collection detection routes through the parser (IsCollection); the name-set checks (base data type,
        // date/time) delegate to the string implementations on Raw. Either way the logic lives in one place, so
        // generators holding a SpiderlyTypeRef read naturally (property.Type.IsEnumerable()) without re-parsing.

        public static bool IsManyToOneType(this SpiderlyTypeRef type) => type?.Raw.IsManyToOneType() ?? false;

        public static bool IsEnumerable(this SpiderlyTypeRef type) => type?.IsCollection ?? false;

        public static bool IsOneToManyType(this SpiderlyTypeRef type) => type?.Raw.IsOneToManyType() ?? false;

        public static bool IsBaseDataType(this SpiderlyTypeRef type) => type?.Raw.IsBaseDataType() ?? false;

        public static bool IsDateTime(this SpiderlyTypeRef type) => type?.Raw.IsDateTime() ?? false;

        public static bool IsDateOnly(this SpiderlyTypeRef type) => type?.Raw.IsDateOnly() ?? false;

        public static bool IsTimeOnly(this SpiderlyTypeRef type) => type?.Raw.IsTimeOnly() ?? false;

        // Reads the already-parsed CoreName directly — round-tripping through Raw would re-run
        // SpiderlyTypeRef.Parse on a tree the caller is holding (once per property mapping).
        public static bool IsEnum(this SpiderlyTypeRef type, ImmutableArray<string> spiderlyEnumNames) =>
            type != null && !spiderlyEnumNames.IsDefaultOrEmpty && spiderlyEnumNames.Contains(type.CoreName);

        /// <summary>
        /// Routes through the single parser (<see cref="SpiderlyTypeRef.IsCollection"/>) so there is exactly one
        /// notion of "is this a collection" — exact outer-type-name matching, not a loose <c>Contains("List")</c>
        /// that would also match a type literally named e.g. <c>Listing</c>.
        /// </summary>
        public static bool IsEnumerable(this string type)
        {
            return SpiderlyTypeRef.Parse(type)?.IsCollection ?? false;
        }

        public static bool IsOneToManyType(this string type)
        {
            if (!type.IsEnumerable())
                return false;

            // Extract inner generic type (e.g., "long" from "List<long>")
            string extractedType = Helpers.ExtractTypeFromGenericType(type);
            return !extractedType.IsBaseDataType();
        }

        /// <summary>
        /// Membership is a lookup into the scalar axis (<see cref="SpiderlyTypeRef.ScalarKindByName"/>)
        /// after unwrapping nullability and a <c>System.</c> qualifier — it must never become a second
        /// hand-maintained scalar list, or a scalar added to the axis silently misclassifies as a
        /// DTO/navigation here. Flat check on purpose: a wrapped type (<c>List&lt;long&gt;</c>) is NOT a
        /// base data type. Guid is the one extra member — a real scalar for classification, but absent
        /// from the axis because it has no TS mapping (emitted as <c>any</c>).
        /// </summary>
        public static bool IsBaseDataType(this string propType)
        {
            if (propType == null)
                return false;

            string core = propType.WithoutNullableSuffix();

            if (core.StartsWith("System."))
                core = core.Substring("System.".Length);

            return core == "Guid" || SpiderlyTypeRef.ScalarKindByName.ContainsKey(core);
        }

        public static bool IsDateTime(this string propType) =>
            propType == "DateTime" || propType == "DateTime?" ||
            propType == "System.DateTime" || propType == "System.DateTime?";

        public static bool IsDateOnly(this string propType) =>
            propType == "DateOnly" || propType == "DateOnly?" ||
            propType == "System.DateOnly" || propType == "System.DateOnly?";

        public static bool IsTimeOnly(this string propType) =>
            propType == "TimeOnly" || propType == "TimeOnly?" ||
            propType == "System.TimeOnly" || propType == "System.TimeOnly?";

        /// <summary>
        /// Strips the trailing nullability marker from a stringified type name.
        /// <c>"int?"</c> -> <c>"int"</c>; <c>"OrderStatusCodes"</c> -> <c>"OrderStatusCodes"</c>.
        /// Tolerates trailing whitespace from upstream type-syntax stringification.
        /// </summary>
        public static string WithoutNullableSuffix(this string typeName)
        {
            // typeName is non-null per every current caller (SpiderlyTypeRef.Raw, etc.); the ?. is
            // defensive legacy style predating nullable reference types, kept as-is for behavior parity.
            return typeName?.TrimEnd().TrimEnd('?')!;
        }

        /// <summary>
        /// Registry-aware enum check. A type is treated as an enum when its (unwrapped, non-nullable) name
        /// appears in <paramref name="spiderlyEnumNames"/> — the set of <c>[SpiderlyEnum]</c>-decorated enum
        /// type names collected by <see cref="PipelineFactory.GetSpiderlyEnumNamesProvider"/>.
        /// <c>[SpiderlyEnum]</c> is the single source of truth — the type name is irrelevant.
        /// </summary>
        public static bool IsEnum(this string type, ImmutableArray<string> spiderlyEnumNames)
        {
            if (type == null || spiderlyEnumNames.IsDefaultOrEmpty)
                return false;

            // Unwrap nullability + collection/generic wrappers through the single parser, so this check
            // and every site that emits the enum name (e.g. the Angular enum import) agree on what the
            // underlying type is. Drift between the two was the original duplicate / "Foo?" import bug.
            // Parse only returns null for a null input; type != null is checked above.
            return spiderlyEnumNames.Contains(SpiderlyTypeRef.Parse(type)!.CoreName);
        }
    }
}
