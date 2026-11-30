using System;

namespace Spiderly.Shared.Attributes.Entity
{
    /// <summary>
    /// <b>Usage:</b> Names the source field of a derived column: a column that the DbContext, a write hook
    /// or the database fills from another property, and that the DTO does not hold. When a save breaks a
    /// unique index on the derived column, the 422 field error points at the source field, which the
    /// client sent (<see cref="Exceptions.UniqueViolation"/>). <br/> <br/>
    ///
    /// <b>Example:</b>
    /// <code>
    /// public class Book : BusinessObject&lt;long&gt;
    /// {
    ///     public string Isbn { get; set; }
    ///
    ///     [ExcludeFromDTO]
    ///     [DerivedFrom(nameof(Isbn))]
    ///     public string IsbnKey { get; set; } // Isbn without hyphens, under a unique index
    /// }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class DerivedFromAttribute : Attribute
    {
        /// <summary>
        /// The name of the property that the column is derived from.
        /// </summary>
        public string SourcePropertyName { get; }

        /// <summary>
        /// Names <paramref name="sourcePropertyName"/> as the source of the column.
        /// </summary>
        public DerivedFromAttribute(string sourcePropertyName)
        {
            SourcePropertyName = sourcePropertyName;
        }
    }
}
