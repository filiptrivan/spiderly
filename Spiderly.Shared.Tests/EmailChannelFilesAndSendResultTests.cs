using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Enums;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// An outbox mail whose content carries files and its own From and Reply-To, sent through the real
    /// <see cref="EmailChannel"/> and senders, with the provider's message id given back to its renderer's
    /// <see cref="IEmailRenderer.AfterSendAsync"/>. The Brevo HTTP edge is a recording
    /// <see cref="HttpMessageHandler"/>; SMTP writes to a pickup directory.
    /// </summary>
    [Trait("Size", "medium")]
    public sealed class EmailChannelFilesAndSendResultTests : IDisposable
    {
        private static readonly byte[] PdfBytes = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31];

        private readonly string _pickupDirectory = Directory.CreateTempSubdirectory("spiderly-smtp-files-").FullName;

        public void Dispose() => Directory.Delete(_pickupDirectory, recursive: true);

        [Fact]
        public async Task A_staged_outbox_mail_with_a_file_reaches_brevo_in_the_attachment_array()
        {
            BrevoEdge brevo = new();
            RecordingRenderer renderer = new(content: WithFile(new EmailContent("Your document", "<p>Attached.</p>")));

            await StageAndDispatchAsync(EmailChannelOver(NewBrevoService(brevo), renderer));

            JsonElement attachment = Assert.Single(brevo.LastPayload().GetProperty("attachment").EnumerateArray());
            Assert.Equal("document.pdf", attachment.GetProperty("name").GetString());
            Assert.Equal(Convert.ToBase64String(PdfBytes), attachment.GetProperty("content").GetString());
            Assert.Equal(["customer@example.com"], EmailsOf(brevo.LastPayload().GetProperty("to")));
        }

        [Fact]
        public async Task The_smtp_sender_attaches_the_same_file()
        {
            RecordingRenderer renderer = new(content: WithFile(new EmailContent("Your document", "<p>Attached.</p>")));

            await EmailChannelOver(NewSmtpService(), renderer)
                .SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

            string eml = File.ReadAllText(Assert.Single(Directory.GetFiles(_pickupDirectory, "*.eml")));
            Assert.Contains("Content-Type: application/pdf; name=document.pdf", eml);
            Assert.Contains(Convert.ToBase64String(PdfBytes), eml);
        }

        [Fact]
        public async Task Brevos_message_id_reaches_the_renderers_after_send_step()
        {
            BrevoEdge brevo = new(answer: """{"messageId":"<abc@relay.example.com>"}""");
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>"));

            await SendToTheCustomerAsync(EmailChannelOver(NewBrevoService(brevo), renderer));

            EmailSendResult result = Assert.Single(renderer.AfterSendResults);
            Assert.Equal("<abc@relay.example.com>", result.MessageId);
            Assert.Equal("customer@example.com", result.Recipient);
        }

        [Fact]
        public async Task An_answer_without_a_message_id_gives_the_after_send_step_none()
        {
            BrevoEdge brevo = new(answer: "");
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>"));

            await EmailChannelOver(NewBrevoService(brevo), renderer)
                .SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

            Assert.Null(Assert.Single(renderer.AfterSendResults).MessageId);
        }

        [Fact]
        public async Task The_smtp_sender_gives_the_after_send_step_no_message_id()
        {
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>"));

            await EmailChannelOver(NewSmtpService(), renderer)
                .SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

            Assert.Null(Assert.Single(renderer.AfterSendResults).MessageId);
        }

        [Fact]
        public async Task A_mail_with_its_own_from_and_reply_to_reaches_brevo_with_them()
        {
            BrevoEdge brevo = new();
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>")
            {
                From = new EmailSender { Email = "sales@brand.example", Name = "Brand Sales" },
                ReplyTo = new EmailSender { Email = "support@brand.example" },
            });

            await SendToTheCustomerAsync(EmailChannelOver(NewBrevoService(brevo), renderer));

            JsonElement payload = brevo.LastPayload();
            Assert.Equal("sales@brand.example", payload.GetProperty("sender").GetProperty("email").GetString());
            Assert.Equal("Brand Sales", payload.GetProperty("sender").GetProperty("name").GetString());
            Assert.Equal("support@brand.example", payload.GetProperty("replyTo").GetProperty("email").GetString());
        }

        [Fact]
        public async Task A_mail_without_its_own_from_and_reply_to_uses_the_configured_sender()
        {
            BrevoEdge brevo = new();
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>"));

            await SendToTheCustomerAsync(EmailChannelOver(NewBrevoService(brevo), renderer));

            JsonElement payload = brevo.LastPayload();
            Assert.Equal("no-reply@example.com", payload.GetProperty("sender").GetProperty("email").GetString());
            Assert.Equal("info@example.com", payload.GetProperty("replyTo").GetProperty("email").GetString());
            Assert.False(payload.TryGetProperty("attachment", out _));
        }

        [Fact]
        public async Task An_admin_mail_with_a_file_goes_to_each_admin_with_the_file_and_its_own_result()
        {
            BrevoEdge brevo = new(answer: """{"messageId":"<id@relay.example.com>"}""");
            RecordingRenderer renderer = new(content: WithFile(new EmailContent("Report", "<p>Attached.</p>")));
            EmailChannel channel = new(
                NewBrevoService(brevo),
                [renderer],
                Options.Create(new NotificationOptions { AdminRecipients = ["ops1@example.com", "ops2@example.com"] }));

            await channel.SendAsync(new DocumentReady(), recipient: null, default);

            Assert.Equal(
                [["ops1@example.com"], ["ops2@example.com"]],
                brevo.Payloads.Select(payload => EmailsOf(payload.GetProperty("to"))));
            Assert.All(brevo.Payloads, payload => Assert.Equal("document.pdf", payload.GetProperty("attachment")[0].GetProperty("name").GetString()));
            Assert.Equal(["ops1@example.com", "ops2@example.com"], renderer.AfterSendResults.Select(result => result.Recipient));
        }

        [Fact]
        public async Task A_plain_admin_mail_whose_renderer_reads_the_results_gets_each_admins_message_id()
        {
            BrevoEdge brevo = new(answer: """{"messageId":"<id@relay.example.com>"}""");
            RecordingRenderer renderer = new(content: new EmailContent("Report", "<p>Body</p>"));
            EmailChannel channel = new(
                NewBrevoService(brevo),
                [renderer],
                Options.Create(new NotificationOptions { AdminRecipients = ["ops1@example.com", "ops2@example.com"] }));

            await channel.SendAsync(new DocumentReady(), recipient: null, default);

            Assert.Equal(
                [("ops1@example.com", "<id@relay.example.com>"), ("ops2@example.com", "<id@relay.example.com>")],
                renderer.AfterSendResults.Select(result => (result.Recipient, result.MessageId)));
        }

        [Fact]
        public async Task A_failing_after_send_step_neither_throws_nor_sends_again()
        {
            BrevoEdge brevo = new();
            RecordingRenderer renderer = new(content: new EmailContent("Subject", "<p>Body</p>"), afterSendThrows: true);

            await EmailChannelOver(NewBrevoService(brevo), renderer)
                .SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

            Assert.Single(brevo.Payloads);
        }

        [Fact]
        public async Task A_typed_renderer_gets_the_result_in_its_typed_after_send_step()
        {
            BrevoEdge brevo = new(answer: """{"messageId":"<typed@relay.example.com>"}""");
            TypedRenderer renderer = new();

            await EmailChannelOver(NewBrevoService(brevo), renderer)
                .SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

            Assert.Equal("<typed@relay.example.com>", renderer.MessageId);
        }

        // ---- helpers ----

        private static EmailContent WithFile(EmailContent content) => new(content.Subject, content.Body)
        {
            Attachments = [EmailAttachment.FromBytes("document.pdf", PdfBytes, "application/pdf")],
        };

        private static Task SendToTheCustomerAsync(EmailChannel channel)
            => channel.SendAsync(new DocumentReady(), new Customer("customer@example.com"), default);

        // Stages the notification as Notifier does (an outbox row per channel, its payload serialized as Outbox does),
        // then dispatches the row's payload through NotificationOutboxHandler, as the outbox dispatcher does. The row
        // holds no file (EmailContent is rendered at delivery), so one test shows the whole path and the rest send
        // through the channel.
        private static async Task StageAndDispatchAsync(EmailChannel channel)
        {
            Customer customer = new("customer@example.com");
            RecordingOutbox outbox = new();
            new Notifier(new OnlyRouter(channel), new RecordingJobClient(), [outbox]).Notify(customer, new DocumentReady());

            NotificationOutboxHandler handler = new(new NotificationDeliveryExecutor(
                new CodeTypeRegistry<INotification>([typeof(DocumentReady)]),
                [channel],
                [new SingleRecipientResolver(customer)],
                NullLogger<NotificationDeliveryExecutor>.Instance));

            await handler.HandleAsync(JsonSerializer.Serialize(Assert.Single(outbox.Payloads)), default);
        }

        private static EmailChannel EmailChannelOver(IEmailingService service, IEmailRenderer renderer)
            => new(service, [renderer], Options.Create(new NotificationOptions()));

        private static EmailOptions ConfiguredOptions() => new()
        {
            EmailSender = new EmailSender { Email = "no-reply@example.com", Name = "Example Shop" },
            EmailReplyTo = new EmailSender { Email = "info@example.com" },
            BrevoApiKey = "test-key",
            SmtpHost = "smtp.example.com",
            SmtpEnableSsl = false, // SmtpClient refuses pickup-directory delivery with SSL on
        };

        private static BrevoEmailingService NewBrevoService(BrevoEdge edge)
            => new(edge, NullLogger<BrevoEmailingService>.Instance, Options.Create(ConfiguredOptions()));

        private EmailingService NewSmtpService()
        {
            EmailingService service = new(NullLogger<EmailingService>.Instance, Options.Create(ConfiguredOptions()));
            service.SmtpClient.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            service.SmtpClient.PickupDirectoryLocation = _pickupDirectory;
            return service;
        }

        private static string[] EmailsOf(JsonElement addresses) =>
            addresses.EnumerateArray().Select(address => address.GetProperty("email").GetString()!).ToArray();

        [OutboxCode("DocumentReady")]
        private sealed class DocumentReady : INotification
        {
            public NotificationDelivery Delivery => NotificationDelivery.Outbox;
        }

        private sealed class Customer : INotificationRecipient, IEmailRecipient
        {
            public Customer(string emailAddress) => EmailAddress = emailAddress;
            public long NotificationRecipientId => 7;
            public string EmailAddress { get; }
        }

        private sealed class RecordingRenderer : IEmailRenderer
        {
            private readonly EmailContent _content;
            private readonly bool _afterSendThrows;

            public RecordingRenderer(EmailContent content, bool afterSendThrows = false)
            {
                _content = content;
                _afterSendThrows = afterSendThrows;
            }

            public List<EmailSendResult> AfterSendResults { get; } = [];
            public Type NotificationType => typeof(DocumentReady);

            public Task<EmailContent?> RenderAsync(INotification notification, INotificationRecipient? recipient, CancellationToken cancellationToken)
                => Task.FromResult<EmailContent?>(_content);

            public Task AfterSendAsync(INotification notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
            {
                if (_afterSendThrows)
                    throw new InvalidOperationException("the record failed");

                AfterSendResults.Add(result);
                return Task.CompletedTask;
            }
        }

        private sealed class TypedRenderer : EmailRenderer<DocumentReady>
        {
            public string? MessageId { get; private set; }

            protected override Task<EmailContent?> RenderAsync(DocumentReady notification, INotificationRecipient? recipient, CancellationToken cancellationToken)
                => Task.FromResult<EmailContent?>(new EmailContent("Subject", "<p>Body</p>"));

            protected override Task AfterSendAsync(DocumentReady notification, INotificationRecipient? recipient, EmailSendResult result, CancellationToken cancellationToken)
            {
                MessageId = result.MessageId;
                return Task.CompletedTask;
            }
        }

        // The Brevo HTTP edge: records each request body and answers 201 with the given body.
        private sealed class BrevoEdge : HttpMessageHandler, IHttpClientFactory
        {
            private readonly string _answer;

            public BrevoEdge(string answer = """{"messageId":"<test@relay.example.com>"}""") => _answer = answer;

            public List<JsonElement> Payloads { get; } = [];

            public JsonElement LastPayload() => Payloads[^1];

            public HttpClient CreateClient(string name) =>
                new(this, disposeHandler: false) { BaseAddress = new Uri("https://api.brevo.com/v3/") };

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Payloads.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone());
                return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(_answer) };
            }
        }

        private sealed class OnlyRouter : INotificationRouter
        {
            private readonly INotificationChannel _channel;
            public OnlyRouter(INotificationChannel channel) => _channel = channel;
            public IReadOnlyCollection<INotificationChannel> ChannelsFor(INotification notification) => [_channel];
        }

        private sealed class RecordingOutbox : IOutbox
        {
            public List<object> Payloads { get; } = [];
            public void Enqueue(string handlerCode, object payload) => Payloads.Add(payload);
        }

        private sealed class SingleRecipientResolver : INotificationRecipientResolver
        {
            private readonly INotificationRecipient _recipient;
            public SingleRecipientResolver(INotificationRecipient recipient) => _recipient = recipient;
            public Task<INotificationRecipient?> ResolveAsync(long recipientId) => Task.FromResult<INotificationRecipient?>(_recipient);
        }
    }
}
