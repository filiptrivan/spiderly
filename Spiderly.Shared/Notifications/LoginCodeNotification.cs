using Spiderly.Shared.Enums;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// The login code mail. <c>SecurityServiceBase.SendLoginVerificationEmail</c> stages it on the outbox with
    /// <see cref="INotifier.Notify(INotification)"/>, so the request never waits on the mail provider, and a failed
    /// send is retried with the same code. The subject and body are the app's
    /// <c>SecurityServiceBase.CreateLoginEmailTemplate</c>, rendered when the code is made.
    /// <para>The notification names its own address (<see cref="IEmailRecipient"/>), because the person asking for a
    /// code may have no account yet. <c>AddSpiderly</c> routes it to the Email channel when authentication and
    /// emailing are on, so an app adds no route of its own.</para>
    /// </summary>
    [OutboxCode("SpiderlyLoginCode")]
    public sealed class LoginCodeNotification : INotification, IEmailNotification, IEmailRecipient
    {
        /// <summary>The canonical address the code was made for.</summary>
        public string Email { get; set; } = null!; // Set at the stage; materialized by the JSON deserializer at delivery

        /// <summary>The mail's subject.</summary>
        public string Subject { get; set; } = null!; // Set at the stage; materialized by the JSON deserializer at delivery

        /// <summary>The mail's body, which holds the code.</summary>
        public string Body { get; set; } = null!; // Set at the stage; materialized by the JSON deserializer at delivery

        /// <summary>Always <see cref="NotificationDelivery.Outbox"/>: the code commits with its mail.</summary>
        public NotificationDelivery Delivery => NotificationDelivery.Outbox;

        /// <inheritdoc/>
        public string EmailAddress => Email;

        /// <inheritdoc/>
        public EmailContent ToEmail() => new(Subject, Body);
    }
}
