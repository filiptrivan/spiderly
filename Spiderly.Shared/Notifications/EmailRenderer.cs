using Spiderly.Shared.Emailing;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// Renders email content for a notification at <b>send time</b>, as an alternative to the notification's
    /// self-contained <see cref="IEmailNotification.ToEmail"/>. Implementations are DI services, so they can inject
    /// a <c>DbContext</c> and load <b>fresh</b> data (async) — use this for data-rich notifications (e.g. an order
    /// confirmation) where a frozen snapshot in the outbox row would go stale.
    ///
    /// <para><see cref="EmailChannel"/> prefers a registered renderer whose <see cref="NotificationType"/> matches
    /// the notification; if none is registered it falls back to <see cref="IEmailNotification.ToEmail"/>. Register
    /// one per notification type: <c>services.AddScoped&lt;IEmailRenderer, OrderConfirmedEmailRenderer&gt;()</c>.</para>
    /// </summary>
    public interface IEmailRenderer
    {
        /// <summary>The notification type this renderer handles.</summary>
        Type NotificationType { get; }

        /// <summary>
        /// Builds the email content from the (rebuilt) notification, loading fresh data as needed. Return
        /// <c>null</c> to skip sending (e.g. the referenced entity no longer exists). <paramref name="recipient"/>
        /// is <c>null</c> for admin/static-config sends.
        /// </summary>
        Task<EmailContent?> RenderAsync(INotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken);

        /// <summary>
        /// Runs after <see cref="EmailChannel"/> sent the content <see cref="RenderAsync"/> gave, once for each
        /// message, with the provider's answer (<see cref="EmailSendResult.MessageId"/>), so a renderer can record
        /// which provider message its notification became. The default does nothing.
        /// </summary>
        /// <remarks>
        /// The mail is already sent here, so <see cref="EmailChannel"/> logs an exception from this step and never
        /// throws it: a throw would make the outbox deliver, and send, the mail again.
        /// </remarks>
        Task AfterSendAsync(INotification notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    /// <summary>
    /// Typed convenience base for <see cref="IEmailRenderer"/> — handles the cast and <see cref="NotificationType"/>.
    /// </summary>
    /// <typeparam name="TNotification">The notification type this renderer handles.</typeparam>
    public abstract class EmailRenderer<TNotification> : IEmailRenderer
        where TNotification : INotification
    {
        /// <inheritdoc/>
        public Type NotificationType => typeof(TNotification);

        /// <inheritdoc/>
        public Task<EmailContent?> RenderAsync(INotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken)
            => RenderAsync((TNotification)notification, recipient, cancellationToken);

        /// <summary>Builds the email content; return <c>null</c> to skip sending. <paramref name="recipient"/> is <c>null</c> for admin/static-config sends.</summary>
        protected abstract Task<EmailContent?> RenderAsync(TNotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken);

        /// <inheritdoc/>
        public Task AfterSendAsync(INotification notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
            => AfterSendAsync((TNotification)notification, recipient, result, cancellationToken);

        /// <summary>
        /// Runs after the channel sent this renderer's content, once for each message, with the provider's answer.
        /// The default does nothing. An exception is logged and never resends the mail (<see cref="IEmailRenderer.AfterSendAsync"/>).
        /// </summary>
        /// <example>
        /// <code>
        /// protected override async Task AfterSendAsync(InvoiceSent notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
        /// {
        ///     Invoice invoice = await _context.DbSet&lt;Invoice&gt;().SingleAsync(i => i.Id == notification.InvoiceId, cancellationToken);
        ///     invoice.ProviderMessageId = result.MessageId;
        ///     await _context.SaveChangesAsync(cancellationToken);
        /// }
        /// </code>
        /// </example>
        protected virtual Task AfterSendAsync(TNotification notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }
}
