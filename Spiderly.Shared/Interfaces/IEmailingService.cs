using Spiderly.Shared.DTO;
using Spiderly.Shared.Emailing;

namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// Provides email sending functionality for the application.
    /// Users can implement this interface to provide their own email service implementation.
    /// </summary>
    public interface IEmailingService
    {
        /// <summary>
        /// Sends a verification email using a pre-defined template
        /// </summary>
        /// <param name="toEmail">The recipient email address</param>
        /// <param name="template">The email template containing subject and body</param>
        Task SendVerificationEmailAsync(string toEmail, EmailVerifyUIDTO template);

        /// <summary>
        /// Sends an email to a single recipient
        /// </summary>
        /// <param name="recipient">The recipient email address</param>
        /// <param name="subject">The email subject</param>
        /// <param name="body">The email body (HTML supported)</param>
        /// <param name="from">Optional sender. If not provided, uses the default sender from settings. Pass <see cref="EmailSender.Name"/> to control the display name shown in the recipient's inbox.</param>
        /// <param name="replyTo">Optional Reply-To. Without it a per-call <paramref name="from"/> override sends with no Reply-To at all (the configured default Reply-To never rides along), so replies to a no-reply override dead-end — pass this to route them to a monitored inbox.</param>
        /// <param name="cc">
        /// Optional Cc addresses, copied on this one message in the order given, so every recipient sees the others and "Reply all" reaches them.
        /// Null or empty sends no Cc. The addresses go out as given: trimming them and removing duplicates is the caller's job.
        /// Which headers the Cc recipients get: <see cref="IOutboundEmailHeaderProvider"/>.
        /// </param>
        Task SendEmailAsync(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null);

        /// <summary>
        /// Sends an email with binary attachments (e.g., PDF documents). Every other parameter, the Cc list
        /// included, works as on <see cref="SendEmailAsync(string, string, string, EmailSender, EmailSender, IEnumerable{string})"/>.
        /// </summary>
        Task SendEmailAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment> attachments, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null);

        /// <summary>
        /// Sends an email to a single recipient, like the two sends above, and gives back the provider's id for the
        /// message, which a consumer keeps to match a later delivery event to this mail. Every parameter works as on
        /// <see cref="SendEmailAsync(string, string, string, IEnumerable{EmailAttachment}, EmailSender, EmailSender, IEnumerable{string})"/>;
        /// null or empty <paramref name="attachments"/> sends no file.
        /// </summary>
        /// <remarks>
        /// The default implementation calls one of those two sends and gives back no id, so an implementation written
        /// before this member works unchanged. <see cref="BrevoEmailingService"/> gives Brevo's <c>messageId</c>;
        /// <see cref="EmailingService"/> (SMTP) gives none.
        /// </remarks>
        async Task<EmailSendResult> SendEmailWithResultAsync(
            string recipient,
            string subject,
            string body,
            IEnumerable<EmailAttachment>? attachments = null,
            EmailSender? from = null,
            EmailSender? replyTo = null,
            IEnumerable<string>? cc = null)
        {
            List<EmailAttachment> files = attachments?.ToList() ?? [];

            if (files.Count > 0)
                await SendEmailAsync(recipient, subject, body, files, from, replyTo, cc);
            else
                await SendEmailAsync(recipient, subject, body, from, replyTo, cc);

            return new EmailSendResult(recipient, messageId: null);
        }

        /// <summary>
        /// Sends the same email to multiple recipients
        /// </summary>
        /// <param name="recipients">List of recipient email addresses</param>
        /// <param name="subject">The email subject</param>
        /// <param name="body">The email body (HTML supported)</param>
        Task SendEmailAsync(List<string> recipients, string subject, string body);

        /// <summary>
        /// Sends an email from a background job with enhanced error logging
        /// </summary>
        /// <param name="recipient">The recipient email address</param>
        /// <param name="subject">The email subject</param>
        /// <param name="body">The email body (HTML supported)</param>
        Task SendEmailFromBackgroundJobAsync(string recipient, string subject, string body);

        /// <summary>
        /// Whether this implementation has enough configuration to actually deliver email.
        /// Used (e.g.) to decide whether to surface a login verification code in dev when delivery
        /// is unavailable. Each implementation checks what it needs (SMTP credentials, an API key, etc.).
        /// </summary>
        bool IsConfigured();
    }
}
