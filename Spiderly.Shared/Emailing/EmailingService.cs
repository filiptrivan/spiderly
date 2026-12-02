using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Interfaces;
using System.Net;
using System.Net.Mail;
using System.Text;

namespace Spiderly.Shared.Emailing
{
    public class EmailingService : IEmailingService
    {
        private readonly SmtpClient _smtpClient;

        /// <summary>The client every send goes through, internal for the tests that read its settings or redirect its delivery.</summary>
        internal SmtpClient SmtpClient => _smtpClient;
        private readonly ILogger<EmailingService> _logger;
        private readonly EmailOptions _emailSettings;
        private readonly IOutboundEmailHeaderProvider? _headerProvider;

        public EmailingService(ILogger<EmailingService> logger, IOptions<EmailOptions> emailOptions, IOutboundEmailHeaderProvider? headerProvider = null)
        {
            _emailSettings = emailOptions.Value;
            _headerProvider = headerProvider;
            _smtpClient = new SmtpClient(_emailSettings.SmtpHost, _emailSettings.SmtpPort)
            {
                Credentials = new NetworkCredential(_emailSettings.EmailSender?.Email, _emailSettings.EmailSenderPassword),
                EnableSsl = _emailSettings.SmtpEnableSsl
            };
            _logger = logger;
        }

        public bool IsConfigured()
        {
            return !string.IsNullOrWhiteSpace(_emailSettings.EmailSender?.Email) &&
                   !string.IsNullOrWhiteSpace(_emailSettings.EmailSenderPassword) &&
                   !string.IsNullOrWhiteSpace(_emailSettings.SmtpHost) &&
                   _emailSettings.SmtpPort > 0;
        }

        public async Task SendVerificationEmailAsync(string toEmail, EmailVerifyUIDTO template)
        {
            using (MailMessage mailMessage = BuildMessage(toEmail, template.Subject, template.Body))
            {
                await _smtpClient.SendMailAsync(mailMessage); // https://stackoverflow.com/questions/11120350/how-to-check-programmatically-if-an-email-is-existing-or-not
            }
        }

        /// <inheritdoc/>
        public async Task SendEmailAsync(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            using (MailMessage mailMessage = BuildMessage(recipient, subject, body, from, replyTo, cc))
            {
                await _smtpClient.SendMailAsync(mailMessage);
            }
        }

        /// <inheritdoc/>
        public async Task SendEmailAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment> attachments, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            await SendEmailWithResultAsync(recipient, subject, body, attachments, from, replyTo, cc);
        }

        /// <inheritdoc/>
        /// <remarks>SMTP gives no message id, so the result's <see cref="EmailSendResult.MessageId"/> is always <c>null</c>.</remarks>
        public async Task<EmailSendResult> SendEmailWithResultAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment>? attachments = null, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            using MailMessage mailMessage = BuildMessage(recipient, subject, body, from, replyTo, cc);

            foreach (EmailAttachment attachment in attachments ?? [])
            {
                if (attachment == null || string.IsNullOrEmpty(attachment.ContentBase64))
                    continue;

                byte[] bytes = Convert.FromBase64String(attachment.ContentBase64);
                MemoryStream stream = new(bytes);
                mailMessage.Attachments.Add(new Attachment(stream, attachment.Name, attachment.ContentType ?? "application/octet-stream"));
            }

            await _smtpClient.SendMailAsync(mailMessage);

            return new EmailSendResult(recipient, messageId: null);
        }

        public async Task SendEmailAsync(List<string> recipients, string subject, string body)
        {
            foreach (string recipient in recipients)
            {
                using (MailMessage mailMessage = BuildMessage(recipient, subject, body))
                {
                    await _smtpClient.SendMailAsync(mailMessage);
                }
            }
        }

        public async Task SendEmailFromBackgroundJobAsync(string recipient, string subject, string body)
        {
            using (MailMessage mailMessage = BuildMessage(recipient, subject, body))
            {
                try
                {
                    await _smtpClient.SendMailAsync(mailMessage);
                }
                catch (Exception ex)
                {
                    // We need to log because exception will not get into api global error handler from the background job
                    _logger.LogError(
                        ex,
                        "We failed to send an email to the recipient: {recipient};",
                        recipient
                    );

                    throw;
                }
            }
        }

        /// <summary>
        /// The one place a message is constructed, so every cross-cutting concern (Reply-To resolution,
        /// app-supplied headers) applies to every send path by construction. The five public methods each
        /// built their own message and had to remember both, which is one line per concern per method to
        /// forget — and a send path added later would silently skip them. A Cc list is not one of those
        /// concerns: only the two sends that take one pass it.
        /// </summary>
        private MailMessage BuildMessage(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            MailMessage mailMessage = new(BuildFromAddress(from), new MailAddress(recipient))
            {
                Subject = subject,
                Body = body,
                BodyEncoding = Encoding.UTF8, // Without this, the email is not sent, and doesn't throw
                IsBodyHtml = true,
            };

            ApplyReplyTo(mailMessage, from, replyTo);

            foreach (string address in cc ?? [])
                mailMessage.CC.Add(new MailAddress(address));

            IDictionary<string, string>? headers = _headerProvider?.HeadersFor(recipient);

            if (headers is { Count: > 0 })
                foreach (KeyValuePair<string, string> header in headers)
                    mailMessage.Headers[header.Key] = header.Value;

            return mailMessage;
        }

        private MailAddress BuildFromAddress(EmailSender? sender)
        {
            EmailSender s = sender ?? _emailSettings.EmailSender;
            return string.IsNullOrWhiteSpace(s.Name)
                ? new MailAddress(s.Email)
                : new MailAddress(s.Email, s.Name);
        }

        private void ApplyReplyTo(MailMessage mailMessage, EmailSender? from, EmailSender? replyTo = null)
        {
            EmailSender? resolved = _emailSettings.ResolveReplyTo(from, replyTo);

            if (string.IsNullOrWhiteSpace(resolved?.Email))
                return;

            // resolved != null past the guard — a null resolved would have returned above.
            mailMessage.ReplyToList.Add(string.IsNullOrWhiteSpace(resolved!.Name)
                ? new MailAddress(resolved.Email)
                : new MailAddress(resolved.Email, resolved.Name));
        }
    }
}
