using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Interfaces;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Spiderly.Shared.Emailing
{
    /// <summary>
    /// Sends transactional emails via the Brevo (formerly Sendinblue) REST API.
    /// Requires a named <c>"Brevo"</c> HttpClient registered through
    /// <see cref="Extensions.StartupExtensions.SpiderlyAddBrevoHttpClient"/>.
    /// </summary>
    public class BrevoEmailingService : IEmailingService
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<BrevoEmailingService> _logger;
        private readonly EmailOptions _emailSettings;
        private readonly IOutboundEmailHeaderProvider? _headerProvider;

        /// <summary>Creates the service. <paramref name="headerProvider"/> is optional app-supplied header decoration.</summary>
        public BrevoEmailingService(
            IHttpClientFactory httpClientFactory,
            ILogger<BrevoEmailingService> logger,
            IOptions<EmailOptions> emailOptions,
            IOutboundEmailHeaderProvider? headerProvider = null)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _emailSettings = emailOptions.Value;
            _headerProvider = headerProvider;
        }

        public bool IsConfigured()
        {
            return !string.IsNullOrWhiteSpace(_emailSettings.BrevoApiKey);
        }

        public async Task SendVerificationEmailAsync(string toEmail, EmailVerifyUIDTO template)
        {
            await SendViaBrevoAsync(toEmail, template.Subject, template.Body);
        }

        /// <inheritdoc/>
        public async Task SendEmailAsync(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            await SendViaBrevoAsync(recipient, subject, body, from, replyTo, cc: cc);
        }

        /// <inheritdoc/>
        public async Task SendEmailAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment> attachments, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            await SendViaBrevoAsync(recipient, subject, body, from, replyTo, attachments, cc);
        }

        /// <inheritdoc/>
        public Task<EmailSendResult> SendEmailWithResultAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment>? attachments = null, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
        {
            return SendViaBrevoAsync(recipient, subject, body, from, replyTo, attachments, cc);
        }

        public async Task SendEmailAsync(List<string> recipients, string subject, string body)
        {
            foreach (string recipient in recipients)
            {
                await SendViaBrevoAsync(recipient, subject, body);
            }
        }

        public async Task SendEmailFromBackgroundJobAsync(string recipient, string subject, string body)
        {
            try
            {
                await SendViaBrevoAsync(recipient, subject, body);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "We failed to send an email to the recipient: {recipient};",
                    recipient
                );

                throw;
            }
        }

        private async Task<EmailSendResult> SendViaBrevoAsync(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<EmailAttachment>? attachments = null, IEnumerable<string>? cc = null)
        {
            EmailSender sender = from ?? _emailSettings.EmailSender;

            Dictionary<string, object> payload = new()
            {
                ["to"] = new[] { new { email = recipient } },
                ["subject"] = subject,
                ["htmlContent"] = body,
            };

            object[]? brevoCc = cc?.Select(address => (object)new { email = address }).ToArray();

            if (brevoCc is { Length: > 0 })
                payload["cc"] = brevoCc;

            payload["sender"] = BuildAddressPayload(sender);

            EmailSender? resolvedReplyTo = _emailSettings.ResolveReplyTo(from, replyTo);

            if (!string.IsNullOrWhiteSpace(resolvedReplyTo?.Email))
                payload["replyTo"] = BuildAddressPayload(resolvedReplyTo!); // resolvedReplyTo != null — the guard just checked resolvedReplyTo?.Email

            IDictionary<string, string>? headers = _headerProvider?.HeadersFor(recipient);

            if (headers is { Count: > 0 })
                payload["headers"] = headers;

            // Brevo expects attachments as [{ name, content }] with base64 content.
            object[]? brevoAttachments = attachments?
                .Where(a => a != null && !string.IsNullOrEmpty(a.ContentBase64))
                .Select(a => (object)new { name = a.Name, content = a.ContentBase64 })
                .ToArray();

            if (brevoAttachments is { Length: > 0 })
                payload["attachment"] = brevoAttachments;

            HttpClient httpClient = _httpClientFactory.CreateClient("Brevo");

            HttpResponseMessage response = await httpClient.PostAsJsonAsync(
                "smtp/email",
                payload
            );

            if (!response.IsSuccessStatusCode)
            {
                string responseBody = await response.Content.ReadAsStringAsync();
                _logger.LogError(
                    "Brevo API error {StatusCode} for recipient {Recipient}: {ResponseBody}",
                    response.StatusCode,
                    recipient,
                    responseBody
                );
                throw new HttpRequestException($"Brevo API returned {response.StatusCode}: {responseBody}");
            }

            return new EmailSendResult(recipient, await ReadMessageIdAsync(response));
        }

        // Brevo answers a transactional send with 201 and {"messageId":"<...>"} (Brevo API reference, POST /v3/smtp/email,
        // read 2026-12-02). The mail is already accepted here, so an answer without a readable id gives a null id
        // rather than an error that would make a caller send it again.
        private async Task<string?> ReadMessageIdAsync(HttpResponseMessage response)
        {
            try
            {
                BrevoSendAnswer? answer = await response.Content.ReadFromJsonAsync<BrevoSendAnswer>();
                return string.IsNullOrWhiteSpace(answer?.MessageId) ? null : answer.MessageId;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                _logger.LogWarning(ex, "Brevo accepted the email but its answer held no readable messageId.");
                return null;
            }
        }

        private sealed class BrevoSendAnswer
        {
            [JsonPropertyName("messageId")]
            public string? MessageId { get; set; }
        }

        // Omit `name` when blank — some clients render an empty display name as literally "".
        private static object BuildAddressPayload(EmailSender address)
        {
            return string.IsNullOrWhiteSpace(address.Name)
                ? new { email = address.Email }
                : new { email = address.Email, name = address.Name };
        }
    }
}
