namespace Spiderly.Shared.Emailing
{
    /// <summary>
    /// What a send gives back: the provider's id for the message, so a consumer can match a later delivery
    /// event (delivered, bounced, opened) to the mail it sent.
    /// </summary>
    public sealed class EmailSendResult
    {
        /// <summary>Creates a send result.</summary>
        /// <param name="recipient">The address the message went to.</param>
        /// <param name="messageId">The provider's id for the message, or <c>null</c> when the provider gives none.</param>
        public EmailSendResult(string recipient, string? messageId)
        {
            Recipient = recipient;
            MessageId = messageId;
        }

        /// <summary>The address the message went to (its To recipient).</summary>
        public string Recipient { get; }

        /// <summary>
        /// The provider's id for the message, such as Brevo's <c>messageId</c> (<see cref="BrevoEmailingService"/>).
        /// It is <c>null</c> for SMTP (<see cref="EmailingService"/>), for an <see cref="Interfaces.IEmailingService"/>
        /// that does not implement <see cref="Interfaces.IEmailingService.SendEmailWithResultAsync"/>, and when an
        /// answer holds no readable id.
        /// </summary>
        public string? MessageId { get; }
    }
}
