using Microsoft.CodeAnalysis;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Diagnostic descriptors emitted by Spiderly source generators, and <see cref="Create"/>, which raises one.
    /// The IDs are one sequence over this class, <see cref="RelationshipDiagnostics"/>,
    /// <see cref="BlobDiagnostics"/> and <see cref="SafeSourceOutput"/>. Add a new ID as the next number
    /// of that sequence. IDs are stable and must not be reused: <c>DiagnosticIdTests</c> checks it.
    /// </summary>
    public static class SpiderlyDiagnostics
    {
        internal const string Category = "Spiderly.CodeGen";

        /// <summary>
        /// Builds a <see cref="SpiderlyGenerationException"/> carrying a located diagnostic.
        /// Pass <paramref name="location"/> as <c>null</c> to use <see cref="Location.None"/>.
        /// </summary>
        public static SpiderlyGenerationException Create(DiagnosticDescriptor descriptor, Location? location, params object?[] args)
            => new SpiderlyGenerationException(Diagnostic.Create(descriptor, location ?? Location.None, args));

        public static readonly DiagnosticDescriptor UnresolvableControllerType = new(
            id: "SPIDERLY001",
            title: "Controller type is not a discovered entity or DTO",
            messageFormat: "Controller {0} type '{1}' on '{2}.{3}' is not discovered as an entity or DTO. The generated Angular client will reference an undefined TypeScript type. Mark the class with [SpiderlyDTO] (for DTOs) or [SpiderlyEntity] (for entities).",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DisplayNamePathInvalidProperty = new(
            id: "SPIDERLY007",
            title: "[DisplayName] path references a property that does not exist",
            messageFormat: "'{0}' is not a property on class '{1}' (referenced by [DisplayName])",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DisplayNameSegmentNotManyToOne = new(
            id: "SPIDERLY008",
            title: "[DisplayName] path segment is not a many-to-one navigation",
            messageFormat: "'{0}' on class '{1}' is not a many-to-one navigation property and cannot be used in a [DisplayName] path",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DisplayNameNavigationTargetNotFound = new(
            id: "SPIDERLY009",
            title: "[DisplayName] navigation target entity not found",
            messageFormat: "Could not find entity '{0}' referenced by property '{1}' on class '{2}' (while resolving [DisplayName] path)",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EntityMissingBusinessObjectBase = new(
            id: "SPIDERLY010",
            title: "Entity missing required BusinessObject<T> / ReadonlyObject<T> base",
            messageFormat: "Entity '{0}' (base: '{1}') cannot resolve its Id type. Every Spiderly entity must inherit — directly or transitively — from BusinessObject<T> or ReadonlyObject<T>.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ControllerPropertyTypeUnresolvable = new(
            id: "SPIDERLY011",
            title: "Controller property type is not resolvable for client generation",
            messageFormat: "Property '{0}.{1}' of type '{2}' cannot be resolved to an entity or DTO for Angular client generation",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor BackendFolderNotFound = new(
            id: "SPIDERLY013",
            title: "Backend folder not found under calling project",
            messageFormat: "Folder '{0}' not found in path '{1}'. File-emitting generators will be skipped.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UnsupportedPrimaryKeyType = new(
            id: "SPIDERLY018",
            title: "Entity primary key type must be int, long, or byte",
            messageFormat: "Entity '{0}' inherits '{1}<{2}>'. Spiderly primary keys must be int, long, or byte. Change '{2}' to one of those, or — if you need a public, non-enumerable identifier — keep a numeric Id and add a separate 'Guid PublicId' property.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DisplayNameOnEntityRequiresPath = new(
            id: "SPIDERLY025",
            title: "[DisplayName] on an entity requires a property path",
            messageFormat: "[DisplayName] on entity '{0}' has no argument. On an entity it must name the property path used as the display value (e.g. [DisplayName(nameof(Name))] or [DisplayName(\"Category.Name\")]); the bare form is only valid on a property.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UITableColumnFieldNotFound = new(
            id: "SPIDERLY026",
            title: "[UITableColumn] field does not exist",
            messageFormat: "[UITableColumn(\"{0}\")] on '{2}.{1}' names a property that exists on neither the '{3}' entity nor its DTO. Check the spelling, or update the attribute if the property was renamed.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor GenericTypeArgumentUnresolved = new(
            id: "SPIDERLY027",
            title: "Generic type argument could not be resolved for a base-class property",
            messageFormat: "Property '{0}' on base class '{1}' is typed as the generic parameter T, but its type argument could not be resolved. A generic base entity declared inside your own project is not supported — declare the property with a concrete type, or inherit BusinessObject<T> directly.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// <c>[Required]</c> is the source of truth for a column's nullability, so an entity property whose
        /// nullable annotation contradicts it has a C# type that lies. The two property kinds lie about
        /// different things, and both are worth failing a build over.
        /// <para>
        /// NAVIGATIONS — the attribute decides outright. <c>ConfigureManyToOneRelationships</c> /
        /// <c>ConfigureOneToOneRelationships</c> call <c>.IsRequired([Required] != null)</c> AFTER
        /// <c>.HasForeignKey()</c>, and that position is what makes it authoritative (measured in
        /// <c>Spiderly.Infrastructure.Tests.RequirednessColumnNullabilityTests</c>). So the annotation cannot
        /// move the column. What it does instead: a navigation annotated non-nullable over a NULLABLE foreign
        /// key makes EF materialize <c>null</c> into a non-nullable property, handing the consumer a
        /// NullReferenceException exactly where the type promised there could not be one.
        /// </para>
        /// <para>
        /// SCALARS — Spiderly configures no requiredness at all, so EF's conventions decide and they split by
        /// direction. <c>[Required]</c> on a nullable-annotated property still yields NOT NULL
        /// (<c>RequiredPropertyAttributeConvention</c> — a DataAnnotation source, which outranks the NRT
        /// convention). A non-nullable annotation with NO <c>[Required]</c> has nothing opposing
        /// <c>NonNullableReferencePropertyConvention</c>, so it silently makes the column NOT NULL: the next
        /// migration alters the schema, and a save that legitimately omits the value writes a default instead
        /// of NULL. Rejecting that disagreement here is what keeps <c>[Required]</c> authoritative for
        /// scalars too, and is why there is deliberately no runtime scalar-requiredness pass.
        /// </para>
        /// <para>
        /// Skipped entirely for a nullable-oblivious consumer, where a bare <c>Category</c> is the ABSENCE of
        /// an annotation rather than a claim of non-nullability.
        /// </para>
        /// </summary>
        public static readonly DiagnosticDescriptor NullabilityRequirednessMismatch = new(
            id: "SPIDERLY028",
            title: "Nullable annotation disagrees with [Required]",
            // Hint ({4}) sits before the rationale so the actionable half is adjacent to the problem, and so
            // the format ends on a period — RS1032 requires a multi-sentence message to be terminated.
            messageFormat: "'{0}.{1}' is {2} but is annotated '{3}'. {4} The annotation and [Required] are two statements about one column and must agree: a disagreement either silently alters the column's nullability or leaves the C# type lying about it.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// Unlike the collection controls in <c>SpiderlyClassFactory</c> — where the id lookup was simply
        /// asked for too early and the fix was to move it into the branches that emit one — this generator
        /// genuinely requires the child's id: the emitted filter case is <c>values.Contains(x.Id)</c>. So the
        /// shape is unsupported rather than mis-sequenced, and the consumer needs a located diagnostic
        /// instead of SPIDERLY024's "This is a bug in Spiderly — please report it".
        /// </summary>
        public static readonly DiagnosticDescriptor CommaSeparatedDisplayNameOverKeylessJunction = new(
            id: "SPIDERLY029",
            title: "[GenerateCommaSeparatedDisplayName] targets a junction with no primary key",
            messageFormat: "[GenerateCommaSeparatedDisplayName] on '{0}.{1}' targets '{2}', a many-to-many junction with no primary key. The generated table filter matches the collection by child Id, which '{2}' does not have. Give '{2}' a BusinessObject<T> base so it has one, or drop the attribute.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// The Angular client builds a controller's URL from its class-level <c>[Route]</c> template.
        /// A template it cannot read falls back to the class name, which the backend may not serve,
        /// so the 404 shows only at run time. This warning names the controller at build time.
        /// Raised by <see cref="Angular.NgControllersGenerator"/>.
        /// </summary>
        public static readonly DiagnosticDescriptor UnreadableControllerRoute = new(
            id: "SPIDERLY033",
            title: "The Angular client cannot read the controller's [Route] template",
            messageFormat: "The Angular client cannot read the [Route] template '{0}' on '{1}', so it calls '/{2}/<Method>' after apiUrl. It reads only 'api/' or '/api/', then literal segments or [controller], then '/[action]' at the end, with no other argument. Change the template, or mark '{1}' with [UIDoNotGenerate] and write its client by hand.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);
    }
}
