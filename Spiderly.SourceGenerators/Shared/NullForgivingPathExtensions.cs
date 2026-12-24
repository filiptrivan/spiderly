namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Makes a dot-notation property path null-forgiving for generated code.
    /// </summary>
    public static class NullForgivingPathExtensions
    {
        /// <summary>
        /// A dot-notation property path made null-forgiving for PROJECTION — read but not dereferenced, e.g.
        /// <c>Project.Name</c> → <c>Project!.Name</c>. Only intermediate segments get <c>!</c>, because any
        /// navigation in the chain may be optional while the final segment is merely read.
        /// <para>
        /// Safe because these paths only land inside an EF-translated <c>Expression&lt;Func&lt;&gt;&gt;</c> or a
        /// Mapster config: EF turns the chain into a LEFT JOIN yielding SQL NULL, and Mapster inserts its own
        /// null-checks for nested access. The operator is erased at compile time, so neither the expression tree
        /// nor the SQL changes — emitting real null checks instead would rewrite the SQL of every generated query.
        /// </para>
        /// </summary>
        public static string AsNullForgivingProjection(this string dotNotation)
            => NullForgiving(dotNotation, dereferenced: false);

        /// <summary>
        /// As <see cref="AsNullForgivingProjection"/>, but for a path whose FINAL segment is dereferenced —
        /// a member is called on it, e.g. <c>Project.Name</c> → <c>Project!.Name!</c> ahead of <c>.ToLower()</c>.
        /// </summary>
        public static string AsNullForgivingDereference(this string dotNotation)
            => NullForgiving(dotNotation, dereferenced: true);

        private static string NullForgiving(string dotNotation, bool dereferenced)
        {
            string[] segments = dotNotation.Split('.');

            // A segment can be a call rather than a property — ClassAnalyzer.GetDisplayNameProperty returns
            // "Id.ToString()" for an entity with no string [DisplayName]. `!` belongs on values, not on calls,
            // so those segments are left alone instead of emitting "Id!.ToString()!".
            for (int i = 0; i < segments.Length; i++)
            {
                bool isFinal = i == segments.Length - 1;
                bool needsOperator = isFinal ? dereferenced : true;

                if (needsOperator && segments[i].Contains("(") == false)
                    segments[i] += "!";
            }

            return string.Join(".", segments);
        }
    }
}
