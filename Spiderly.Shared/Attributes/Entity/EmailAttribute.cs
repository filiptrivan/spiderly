using System;

namespace Spiderly.Shared.Attributes.Entity
{
    /// <summary>
    /// <b>Usage:</b> Validates that a string property value is a valid email address.
    /// This attribute provides both <i>server-side</i> and <i>client-side</i> validation.
    /// An address with two dots in a row (<c>a..b@example.com</c>) is refused, since <c>MailAddress</c> throws on it from .NET 10.
    /// <br/><br/>
    /// <b>Example:</b>
    /// <code>
    /// public class User : BusinessObject&lt;long&gt;
    /// {
    ///     [Email] // Must be a valid email address
    ///     public string Email { get; set; }
    /// }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class EmailAttribute : Attribute
    {
    }
}
