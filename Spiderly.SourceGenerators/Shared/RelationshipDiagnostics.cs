using Microsoft.CodeAnalysis;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Diagnostics for a relationship between entities: a foreign key, a many-to-one with [WithMany],
    /// a one-to-one with [WithOne], and a many-to-many join. Its IDs come from the one sequence that
    /// <see cref="SpiderlyDiagnostics"/> describes.
    /// </summary>
    public static class RelationshipDiagnostics
    {
        public static readonly DiagnosticDescriptor ManyToManyRequiresExactlyTwoWithMany = new(
            id: "SPIDERLY002",
            title: "Many-to-many entity requires exactly two [M2MWithMany] properties",
            messageFormat: "Entity '{0}' is a many-to-many join but has {1} properties marked with [M2MWithMany] — exactly two are required, one on each side of the join",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ForeignKeyPropertyNotFound = new(
            id: "SPIDERLY003",
            title: "[ForeignKey] references a property that does not exist",
            messageFormat: "[ForeignKey(nameof({0}))] on '{1}.{2}' references a property that does not exist on '{1}'",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ForeignKeyTypeMismatch = new(
            id: "SPIDERLY004",
            title: "Foreign key type does not match target primary key",
            messageFormat: "Foreign key '{0}.{1}' is '{2}' but target '{3}.Id' is '{4}'. FK and PK types must match.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ForeignKeyAmbiguous = new(
            id: "SPIDERLY005",
            title: "Foreign key is ambiguous — multiple convention matches",
            messageFormat: "Ambiguous FK pair for '{0}.{1}' — multiple scalar properties match convention '{2}'. Use [ForeignKey(nameof(...))] to disambiguate.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ForeignKeyNullabilityMismatch = new(
            id: "SPIDERLY006",
            title: "Foreign key nullability does not match navigation property",
            messageFormat: "Nullability mismatch on '{0}': navigation '{1}' is {2} but FK '{3}' is {4} ({5}) — {6}",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OneToManyMissingM2MWithMany = new(
            id: "SPIDERLY012",
            title: "One-to-many back-reference missing [M2MWithMany]",
            messageFormat: "Entity '{0}' declares a one-to-many collection that requires a matching [M2MWithMany] attribute on the opposite side of the join but none was found",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ManyToOneMissingWithMany = new(
            id: "SPIDERLY015",
            title: "Many-to-one navigation missing [WithMany] attribute",
            messageFormat: "ManyToOne navigation '{0}.{1}' is missing [WithMany]. Add [WithMany(nameof({2}.<BackCollectionName>))] to this property and declare 'public virtual List<{0}> <BackCollectionName> {{ get; }} = new();' on '{2}'.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor WithManyTargetCollectionNotFound = new(
            id: "SPIDERLY016",
            title: "[WithMany] target collection does not exist on the related entity",
            messageFormat: "[WithMany(\"{0}\")] on '{1}.{2}' requires '{3}' to declare a 'List<{1}>' property named '{0}'. Add it to '{3}'.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor WithManyTargetCollectionElementTypeMismatch = new(
            id: "SPIDERLY017",
            title: "[WithMany] target collection has the wrong element type",
            messageFormat: "[WithMany(\"{0}\")] on '{1}.{2}' expects '{3}.{0}' to contain '{1}', but it contains '{4}'. Either fix the collection element type or change the [WithMany] target.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OneToOneOnBothSides = new(
            id: "SPIDERLY019",
            title: "[WithOne] declared on both sides of a one-to-one",
            messageFormat: "Both '{0}.{1}' and '{2}.{3}' carry [WithOne]. Exactly one side (the dependent / FK holder) may carry it; remove [WithOne] from the principal and declare a plain single-valued navigation there.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OneToOneInverseNavNotFound = new(
            id: "SPIDERLY020",
            title: "[WithOne] inverse navigation does not exist on the principal entity",
            messageFormat: "[WithOne(\"{0}\")] on '{1}.{2}' requires '{3}' to declare a single-valued 'public virtual {1} {0}' navigation. Add it to '{3}', or use the parameterless [WithOne] for a unidirectional 1-1.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OneToOneRequiredOnPrincipal = new(
            id: "SPIDERLY021",
            title: "[Required] on the principal navigation of a one-to-one is unenforceable",
            messageFormat: "[Required] on principal navigation '{0}.{1}' is unenforceable: a unique FK index guarantees at most one dependent, never at least one. Configure requiredness on the dependent ([WithOne]) side instead, or enforce it in an OnAfterInsert hook.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OneToOneSelfReferential = new(
            id: "SPIDERLY022",
            title: "Self-referential one-to-one is not supported",
            messageFormat: "[WithOne] on '{0}.{1}' targets the declaring entity '{0}'. Self-referential 1-1 is not supported in this version.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ComplexManyToManyListWithoutWritableFields = new(
            id: "SPIDERLY023",
            title: "[ComplexManyToManyList] junction has no data column without [ReadOnly] or [SystemColumn]",
            messageFormat: "Junction '{0}' referenced by [ComplexManyToManyList] on '{1}' has no data column without [ReadOnly] or [SystemColumn] beside its two FKs. Only such columns tell a linked row from a placeholder, so this junction would link every row on save. Use a plain collection (simple many-to-many) instead, or add a data column without those marks to '{0}'.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor OrderedChildParentServerOwned = new(
            id: "SPIDERLY035",
            title: "The parent link of a [UIOrderedOneToMany] child is server-owned",
            messageFormat: "The link '{0}.{1}' is server-owned ([ReadOnly] or [SystemColumn], on the link or its explicit foreign key), but '{2}.{3}' is [UIOrderedOneToMany]. A save of '{2}' writes this link through the body of '{0}', and a server-owned link is never written from a body, so each new '{0}' would lose its parent. Remove the mark.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}
