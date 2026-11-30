using FluentValidation;
using FluentValidation.Validators;

namespace Spiderly.Shared.FluentValidation
{
    /// <summary>
    /// Refuses an email address with two dots in a row, in the local part (<c>a..b@example.com</c>) or the domain
    /// (<c>a@example..com</c>). FluentValidation's <c>EmailAddress()</c> accepts such an address. From .NET 10,
    /// <see cref="System.Net.Mail.MailAddress"/> throws <see cref="System.FormatException"/> on it, and
    /// Spiderly's mail senders build a <c>MailAddress</c>. Without this rule the save passes and the mail
    /// never goes.
    /// <para>
    /// It checks <c>..</c> itself and does not ask <c>MailAddress.TryCreate</c>: on .NET 9 that accepts
    /// <c>a..b@example.com</c>, and on every runtime it accepts a display-name form such as
    /// <c>Ana &lt;a@example.com&gt;</c>, which is not an address a person types into an email field.
    /// </para>
    /// <para>
    /// Its message is FluentValidation's own email message (<c>EmailValidator</c>). So the person sees the
    /// same text, in the same language, as for any other invalid address. A null value passes, as it does
    /// for <c>EmailAddress()</c>: <c>[Required]</c> owns that case.
    /// </para>
    /// </summary>
    public sealed class NoConsecutiveDotsValidator<T> : PropertyValidator<T, string>
    {
        /// <summary>
        /// The validator's name, which FluentValidation also gives each failure as its error code.
        /// </summary>
        public override string Name => nameof(NoConsecutiveDotsValidator<T>);

        /// <summary>
        /// True when <paramref name="value"/> is null or holds no two dots in a row.
        /// </summary>
        public override bool IsValid(ValidationContext<T> context, string value)
        {
            return value == null || !value.Contains("..");
        }

        /// <inheritdoc/>
        protected override string GetDefaultMessageTemplate(string errorCode)
        {
            return Localized(errorCode, "EmailValidator");
        }
    }

    /// <summary>
    /// The rule-builder form of <see cref="NoConsecutiveDotsValidator{T}"/>, which generated validation rules call.
    /// </summary>
    public static class NoConsecutiveDotsValidatorExtensions
    {
        /// <summary>
        /// The generated rule for an <c>[Email]</c> property chains this after <c>EmailAddress()</c>.
        /// </summary>
        public static IRuleBuilderOptions<T, string> NoConsecutiveDots<T>(this IRuleBuilder<T, string> ruleBuilder)
        {
            return ruleBuilder.SetValidator(new NoConsecutiveDotsValidator<T>());
        }
    }
}
