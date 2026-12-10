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
    /// neither is skipped. For <see cref="INotifier.Notify(INotificationRecipient, INotification)"/> it reads the address from the recipient's
    /// <see cref="IEmailRecipient"/>; for <see cref="INotifier.NotifyAdmins"/> (null recipient) it sends to the
    /// configured operator recipients, unless the notification names its own address (an <see cref="IEmailRecipient"/>
    /// notification, sent with <see cref="INotifier.Notify(INotification)"/>). After each send it gives the renderer the send's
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

            List<EmailSendResult> results = await SendContentAsync(content, (object?)recipient ?? notification as IEmailRecipient, resultsAreRead: renderer != null);

            if (renderer != null)
                foreach (EmailSendResult result in results)
                    await AfterSendAsync(renderer, notification, recipient, result, cancellationToken);
        }

        // A null recipient sends to the admins. A self-addressed notification (INotifier.Notify(notification)) is
        // its own recipient.
        private async Task<List<EmailSendResult>> SendContentAsync(EmailContent content, object? recipient, bool resultsAreRead)
        {
            if (recipient == null)
                return await SendToAdminsAsync(content, resultsAreRead);

            if (recipient is IEmailRecipient emailRecipient
                && !string.IsNullOrWhiteSpace(emailRecipient.EmailAddress))
            {
                return [await SendOneAsync(emailRecipient.EmailAddress, content)];
            }

            return []; // recipient has no email address — skip
        }

        // Admin/static send (NotifyAdmins) → the configured admin recipient list.
        private async Task<List<EmailSendResult>> SendToAdminsAsync(EmailContent content, bool resultsAreRead)
        {
            List<string> adminRecipients = _options.AdminRecipients;
            if (adminRecipients == null || adminRecipients.Count == 0)
                return [];

            // The list send takes only a subject and a body and gives no result. Content with its own files or
            // addresses, or a renderer that reads the results, takes one send per admin.
            if (content.HoldsOnlySubjectAndBody && !resultsAreRead)
            {
                await _emailingService.SendEmailAsync(adminRecipients, content.Subject, content.Body);
                return [];
            }

            List<EmailSendResult> results = [];
            foreach (string address in adminRecipients)
                results.Add(await SendOneAsync(address, content));

            return results;
        }

        private Task<EmailSendResult> SendOneAsync(string address, EmailContent content)
            => _emailingService.SendEmailWithResultAsync(address, content.Subject, content.Body, content.Attachments, content.From, content.ReplyTo);

        // Why an exception is logged and not thrown: IEmailRenderer.AfterSendAsync.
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
                    "The after-send step of {Renderer} failed for the email to {Recipient} (provider message id {ProviderMessageId}); the email is sent and is not sent again.",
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
