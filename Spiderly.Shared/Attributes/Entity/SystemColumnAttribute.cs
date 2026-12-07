using System;

namespace Spiderly.Shared.Attributes.Entity
{
    /// <summary>
    /// <b>Usage:</b> Marks a property of a <c>BusinessObject&lt;T&gt;</c> as a system column. A
    /// system column is one that no person reads to decide, and that changes with nothing in the
    /// world: a "last read at" stamp, a queue stamp. A save whose modified properties all carry
    /// the mark writes the row, but keeps <c>Version</c> and <c>ModifiedAt</c>. So the write does
    /// not make a form that someone has open stale. A save that also modifies an unmarked
    /// property, or that touches <c>Version</c> itself, raises <c>Version</c> and stamps
    /// <c>ModifiedAt</c> as usual. So a real conflict is still refused. Hibernate's
    /// <c>@OptimisticLock(excluded = true)</c> follows the same rule. <br/> <br/>
    ///
    /// Do not mark a column only because a job writes it. A column that a person acts on, such as
    /// a status or an amount, must raise <c>Version</c>. If it does not, a stale form can
    /// overwrite it with no error. <br/> <br/>
    ///
    /// The row's <c>Version</c> is still the concurrency token of a marked write. So a system
    /// write is refused when a person saved the row after the system read it. Two writers of one
    /// marked column can overwrite each other, so give each marked column one writer. <br/> <br/>
    ///
    /// <b>Example:</b>
    /// <code>
    /// public class Subscription : BusinessObject&lt;long&gt;
    /// {
    ///     public string PlanName { get; set; }
    ///
    ///     [SystemColumn] // a sync job stamps it on each read of the billing provider
    ///     public DateTime? LastSyncedAt { get; set; }
    /// }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class SystemColumnAttribute : Attribute
    {
    }
}
