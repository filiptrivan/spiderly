using Hangfire;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Enums;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// Default <see cref="INotifier"/>. Asks the router for the notification's channels, then fans
    /// out one delivery per channel according to the notification's <see cref="INotification.Delivery"/>:
    /// <c>FireNow</c> enqueues a Hangfire <see cref="NotificationDeliveryJob"/>; <c>Outbox</c> stages a row via
    /// <see cref="IOutbox"/> (must be inside <c>WithTransactionAsync</c>).
    /// </summary>
    public class Notifier : INotifier
    {
        private readonly INotificationRouter _router;
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly IEnumerable<IOutbox> _outboxes;
        private readonly ILogger<Notifier>? _logger;

        /// <summary>Creates the notifier. <paramref name="outboxes"/> is empty unless <c>AddOutbox</c> was called.</summary>
        public Notifier(
            INotificationRouter router,
            IBackgroundJobClient backgroundJobClient,
            IEnumerable<IOutbox> outboxes,
            ILogger<Notifier>? logger = null)
        {
            _router = router;
            _backgroundJobClient = backgroundJobClient;
            _outboxes = outboxes;
            _logger = logger;
        }

        /// <inheritdoc/>
        public void Notify(INotificationRecipient recipient, INotification notification)
            => Dispatch(notification, recipient?.NotificationRecipientId);

        /// <inheritdoc/>
        public void NotifyAdmins(INotification notification)
        {
            // The Email channel sends a recipient-less IEmailRecipient notification to its own address, so this
            // check keeps each entry point's meaning (EmailChannel.SendAsync).
            if (notification is IEmailRecipient)
                throw new ArgumentException(
                    $"{notification.GetType().Name} names its own address (IEmailRecipient). Send it with Notify(notification), not NotifyAdmins.",
                    nameof(notification));

            Dispatch(notification, recipientId: null);
        }

        /// <inheritdoc/>
        public void Notify(INotification notification)
        {
            if (notification is not IEmailRecipient)
                throw new ArgumentException(
                    $"{notification.GetType().Name} names no address of its own. Implement IEmailRecipient, or send it with Notify(recipient, notification) or NotifyAdmins.",
                    nameof(notification));

            Dispatch(notification, recipientId: null);
        }

        private void Dispatch(INotification notification, long? recipientId)
        {
            IReadOnlyCollection<INotificationChannel> channels = _router.ChannelsFor(notification);
            if (channels.Count == 0)
            {
                // Dropping in silence is what made an unrouted notification look alive end to end.
                // NotificationRoutingValidator catches the renderer-backed case at boot; this covers
                // the rest (a notification carrying its own ToEmail, or a route added then removed).
                _logger?.LogWarning(
                    "Notification {NotificationType} was dispatched but is routed to no channel, so nothing was sent. "
                    + "Add a route in AddNotifications(...) or stop dispatching it.",
                    notification.GetType().Name);
                return;
            }

            // Serialized once (via the shared envelope) and re-used per channel; rebuilt at delivery from code + JSON.
            OutboxEnvelope envelope = OutboxEnvelope.For(notification);
            string code = envelope.Code;
            string data = envelope.Data;

            foreach (INotificationChannel channel in channels)
            {
                switch (notification.Delivery)
                {
                    case NotificationDelivery.FireNow:
                        _backgroundJobClient.EnqueueJob<NotificationDeliveryJob>(
                            job => job.DeliverAsync(code, data, recipientId, channel.Code));
                        break;

                    case NotificationDelivery.Outbox:
                        IOutbox outbox = _outboxes.FirstOrDefault()
                            ?? throw new InvalidOperationException(
                                $"Notification {notification.GetType().Name} uses NotificationDelivery.Outbox, but the outbox is not enabled. Call spiderly.AddOutbox<TOutbox>().");

                        outbox.Enqueue(NotificationOutboxHandler.HandlerCode, new NotificationOutboxPayload
                        {
                            Code = code,
                            Data = data,
                            RecipientId = recipientId,
                            ChannelCode = channel.Code,
                        });
                        break;

                    default:
                        throw new InvalidOperationException($"Unhandled NotificationDelivery '{notification.Delivery}'.");
                }
            }
        }
    }
}
