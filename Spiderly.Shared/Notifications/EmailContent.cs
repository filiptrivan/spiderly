using Spiderly.Shared.Emailing;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// Rendered email content produced by a notification's <see cref="IEmailNotification.ToEmail"/> or an
    /// <see cref="IEmailRenderer"/>. It is rendered at delivery time and never stored in the outbox row, so a file
    /// it carries costs the row nothing.
    /// </summary>
    public class EmailContent
    {
        /// <summary>Creates email content.</summary>
        /// <param name="subject">The email subject.</param>
        /// <param name="body">The email body (HTML supported).</param>
        public EmailContent(string subject, string body)
        {
            Subject = subject;
            Body = body;
        }

        /// <summary>The email subject line.</summary>
        public string Subject { get; }

        /// <summary>The email body (HTML supported).</summary>
        public string Body { get; }

        /// <summary>
        /// The files the email carries, each a name, its content and a content type
        /// (<see cref="EmailAttachment.FromBytes"/>). Empty sends no file.
        /// </summary>
        /// <example>
        /// <code>
        /// new EmailContent("Your invoice", body) { Attachments = [EmailAttachment.FromBytes("invoice.pdf", pdfBytes, "application/pdf")] };
        /// </code>
        /// </example>
        public IReadOnlyList<EmailAttachment> Attachments { get; init; } = [];

        /// <summary>The email's own sender. Null sends from the configured sender, as <see cref="IEmailingService"/> does without a <c>from</c>.</summary>
        public EmailSender? From { get; init; }

        /// <summary>The email's own Reply-To. Null resolves the Reply-To as <see cref="IEmailingService"/> does without a <c>replyTo</c>.</summary>
        public EmailSender? ReplyTo { get; init; }

        /// <summary>Whether the content holds no file and no own address, so a send that takes only a subject and a body sends all of it.</summary>
        internal bool HoldsOnlySubjectAndBody => Attachments.Count == 0 && From == null && ReplyTo == null;
    }
}
