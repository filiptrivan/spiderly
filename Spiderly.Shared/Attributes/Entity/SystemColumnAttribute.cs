using System;

namespace Spiderly.Shared.Attributes.Entity
{
    /// <summary>
    /// <b>Usage:</b> Put it on a property that only backend code writes, and that no person reads to
    /// decide. Examples are a "last synced at" time or a queue time. <br/> <br/>
    ///
    /// A save that changes only such properties keeps <c>Version</c> and <c>ModifiedAt</c>. So a
    /// background write does not make an open form stale. A save that also changes an unmarked
    /// property, or <c>Version</c> itself, raises <c>Version</c> and sets <c>ModifiedAt</c>. The
    /// generated save path never writes the property, as with <c>[ReadOnly]</c>. <br/> <br/>
    ///
    /// Never put it on a column that a person acts on, such as a status or an amount. When to use
    /// it, and its limits: the "System columns" section of the Spiderly docs, "Add a new entity" page.
    /// <br/> <br/>
    ///
    /// <b>Example:</b>
    /// <code>
    /// public class Subscription : BusinessObject&lt;long&gt;
    /// {
    ///     public string PlanName { get; set; }
    ///
    ///     [SystemColumn] // a sync job sets it on each read of the billing provider
    ///     public DateTime? LastSyncedAt { get; set; }
    /// }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class SystemColumnAttribute : Attribute
    {
    }
}
