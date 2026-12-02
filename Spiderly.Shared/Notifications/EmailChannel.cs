using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// The built-in Email notification channel — the one channel Spiderly core ships. Builds content from a
    /// registered <see cref="IEmailRenderer"/> for the notification type (preferred — can load fresh data), falling
    /// back to the notification's self-contained <see cref="IEmailNotification.ToEmail"/>; a notification with
    /// neither is skipped. For <see cref="INotifier.Notify"/> it reads the address from the recipient's
    /// <see cref="IEmailRecipient"/>; for <see cref="INotifier.NotifyAdmins"/> (null recipient) it sends to the
    /// configured operator recipients. After each send it gives the renderer the send's
    /// <see cref="EmailSendResult"/> (<see cref="IEmailRenderer.AfterSendAsync"/>).
    /// </summary>
    public class EmailChannel : INotificationChannel
    {
        private readonly IEmailingService _emailingService;
        private readonly IEnumerable<IEmailRenderer> _renderers;
        private readonly NotificationOptions _options;
        private readonly ILogger<EmailChannel> _logger;

        /// <summary>Creates the Email channel over the app's emailing service, registered renderers, and options.</summary>
        public EmailChannel(
            IEmailingService emailingService,
            IEnumerable<IEmailRenderer> renderers,
            IOptions<NotificationOptions> options,
            ILogger<EmailChannel>? logger = null)
        {
            _emailingService = emailingService;
            _renderers = renderers;
            _options = options.Value;
            _logger = logger ?? NullLogger<EmailChannel>.Instance;
        }

        /// <summary>The Email channel code, also exposed as a const so routing config can avoid a magic string.</summary>
        public const string ChannelCode = "Email";

        /// <inheritdoc/>
        public string Code => ChannelCode;

        /// <inheritdoc/>
        public bool IsConfigured => _emailingService.IsConfigured();

        /// <inheritdoc/>
        public async Task SendAsync(INotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken)
        {
            IEmailRenderer? renderer = _renderers.FirstOrDefault(r => r.NotificationType == notification.GetType());

            EmailContent? content = await ResolveContentAsync(renderer, notification, recipient, cancellationToken);
            if (content == null)
                return; // no renderer + not an IEmailNotification, or the renderer chose to skip

            List<EmailSendResult> results = await SendContentAsync(content, recipient);

            if (renderer != null)
                foreach (EmailSendResult result in results)
                    await AfterSendAsync(renderer, notification, recipient, result, cancellationToken);
        }

        private async Task<List<EmailSendResult>> SendContentAsync(EmailContent content, INotificationRecipient? recipient)
        {
            if (recipient == null)
                return await SendToAdminsAsync(content);

            if (recipient is IEmailRecipient emailRecipient
                && !string.IsNullOrWhiteSpace(emailRecipient.EmailAddress))
            {
                return [await SendOneAsync(emailRecipient.EmailAddress, content)];
            }

            return []; // recipient has no email address — skip
        }

        // Admin/static send (NotifyAdmins) → the configured admin recipient list.
        private async Task<List<EmailSendResult>> SendToAdminsAsync(EmailContent content)
        {
            List<string> adminRecipients = _options.AdminRecipients;
            if (adminRecipients == null || adminRecipients.Count == 0)
                return [];

            // The list send takes only a subject and a body and gives no id. Content with its own files or addresses
            // goes out one message per admin, so each message keeps them and gets its id.
            if (content.Attachments.Count == 0 && content.From == null && content.ReplyTo == null)
            {
                await _emailingService.SendEmailAsync(adminRecipients, content.Subject, content.Body);
                return adminRecipients.Select(address => new EmailSendResult(address, messageId: null)).ToList();
            }

            List<EmailSendResult> results = [];
            foreach (string address in adminRecipients)
                results.Add(await SendOneAsync(address, content));

            return results;
        }

        private Task<EmailSendResult> SendOneAsync(string address, EmailContent content)
            => _emailingService.SendEmailWithResultAsync(address, content.Subject, content.Body, content.Attachments, content.From, content.ReplyTo);

        // The mail is out: a throw here would make the outbox deliver, and send, it again (IEmailRenderer.AfterSendAsync).
        private async Task AfterSendAsync(IEmailRenderer renderer, INotification notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
        {
            try
            {
                await renderer.AfterSendAsync(notification, recipient, result, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "The after-send step of {Renderer} failed for the email to {Recipient} (provider message id {MessageId}); the email is sent and is not sent again.",
                    renderer.GetType().Name,
                    result.Recipient,
                    result.MessageId);
            }
        }

        // Prefer a registered renderer (can load fresh data) over the notification's self-contained ToEmail().
        private static async Task<EmailContent?> ResolveContentAsync(IEmailRenderer? renderer, INotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken)
        {
            if (renderer != null)
                return await renderer.RenderAsync(notification, recipient, cancellationToken);

            if (notification is IEmailNotification emailNotification)
                return emailNotification.ToEmail();

            return null;
        }
    }
}
