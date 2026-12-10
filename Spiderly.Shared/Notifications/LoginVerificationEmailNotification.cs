using Spiderly.Shared.Enums;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Notifications
{
    /// <summary>
    /// The login code mail. <c>SecurityServiceBase.SendLoginVerificationEmail</c> stages it on the outbox, so the
    /// request never waits on the mail provider, and the outbox retries a failed send with the same code. The subject
    /// and body are the app's <c>SecurityServiceBase.CreateLoginEmailTemplate</c>, rendered when the code is made.
    /// <para>The notification names its own address (<see cref="IEmailRecipient"/>), because the person asking for a
    /// code may have no account yet, so it goes through <see cref="INotifier.Notify(INotification)"/>.
    /// <c>AddSpiderly</c> routes it to the Email channel when authentication and emailing are on, so an app adds no
    /// route of its own.</para>
    /// </summary>
    /// <remarks>Each property is set at the stage, and the JSON deserializer sets it again at delivery.</remarks>
    [OutboxCode("SpiderlyLoginVerificationEmail")]
    public sealed class LoginVerificationEmailNotification : INotification, IEmailNotification, IEmailRecipient
    {
        /// <summary>The canonical address the code was made for.</summary>
        public string EmailAddress { get; set; } = null!;

        /// <summary>The mail's subject.</summary>
        public string Subject { get; set; } = null!;

        /// <summary>The mail's body, which holds the code.</summary>
        public string Body { get; set; } = null!;

        /// <summary>Always <see cref="NotificationDelivery.Outbox"/>: the code's mail must not be lost.</summary>
        public NotificationDelivery Delivery => NotificationDelivery.Outbox;

        /// <inheritdoc/>
        public EmailContent ToEmail() => new(Subject, Body);
    }
}
