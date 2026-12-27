using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Spiderly.Security.DTO;
using Spiderly.Security.Interfaces;
using Spiderly.Security.Services;
using Spiderly.Shared;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;

namespace Spiderly.Security.Tests
{
    /// <summary>
    /// The login code mail rides the outbox: <see cref="SecurityServiceBase{TUser, TUserExternalLogin}.SendLoginVerificationEmail"/>
    /// stages one <see cref="LoginVerificationEmailNotification"/> and answers with no call to the mail provider; a failed send keeps
    /// the code valid and is retried; and an app's <c>CreateLoginEmailTemplate</c> is the mail that goes out. Over the
    /// real notifier, Email channel and outbox sweep, on a SQLite file.
    /// </summary>
    [Trait("Size", "medium")]
    public class LoginVerificationEmailOutboxTests
    {
        private const string Email = "kupac@example.com";
        private const string BrowserId = "browser-1";

        [Fact]
        public async Task A_login_code_request_stages_one_outbox_message_with_the_code_and_answers_without_a_send()
        {
            await using Harness harness = new();

            SendLoginVerificationEmailResultDTO result = await harness.RequestCodeAsync();

            Assert.Equal(string.Empty, result.Message);
            Assert.Null(result.VerificationCode);
            Assert.Empty(harness.Emailing.Sent);
            TestOutboxMessage message = Assert.Single(await harness.ReadMessagesAsync());
            Assert.Equal(NotificationOutboxHandler.HandlerCode, message.HandlerCode);
            Assert.Null(message.DispatchedAt);
            Assert.Contains(await harness.ReadIssuedCodeAsync(), message.Payload);
        }

        [Fact]
        public async Task The_login_code_mail_leaves_right_after_the_commit_with_no_sweep_run()
        {
            await using Harness harness = new();
            await harness.StartInstantSenderAsync();

            await harness.RequestCodeAsync();

            await harness.WaitUntilSentAsync();
            SentEmail sent = Assert.Single(harness.Emailing.Sent);
            Assert.Contains(await harness.ReadIssuedCodeAsync(), sent.Body);
        }

        [Fact]
        public async Task A_failed_send_leaves_the_code_valid_and_the_message_is_retried_with_it()
        {
            await using Harness harness = new();
            await harness.RequestCodeAsync();
            string code = await harness.ReadIssuedCodeAsync();

            harness.Emailing.Fail = true;
            await harness.SweepAsync();

            TestOutboxMessage failed = Assert.Single(await harness.ReadMessagesAsync());
            Assert.Null(failed.DispatchedAt);
            Assert.Equal(1, failed.AttemptCount);
            Assert.NotNull(failed.NextAttemptAt);
            LoginVerificationTokenDTO token = await harness.JwtAuthManager.ValidateAndGetLoginVerificationTokenDTOAsync(code, BrowserId, Email);
            Assert.Equal(Email, token.Email);

            harness.Emailing.Fail = false;
            harness.Clock.SetUtcNow(new DateTimeOffset(failed.NextAttemptAt!.Value, TimeSpan.Zero));
            await harness.SweepAsync();

            Assert.NotNull(Assert.Single(await harness.ReadMessagesAsync()).DispatchedAt);
            SentEmail sent = Assert.Single(harness.Emailing.Sent);
            Assert.Equal(Email, sent.Recipient);
            Assert.Contains(code, sent.Body);
        }

        [Fact]
        public async Task An_apps_own_login_mail_is_the_mail_the_notification_sends()
        {
            await using Harness harness = new();
            await harness.RequestCodeAsync();
            string code = await harness.ReadIssuedCodeAsync();

            await harness.SweepAsync();

            SentEmail sent = Assert.Single(harness.Emailing.Sent);
            Assert.Equal(Email, sent.Recipient);
            Assert.Equal($"Tvoj kod: {code}", sent.Subject);
            Assert.Equal($"<p>Kod za prijavu je <b>{code}</b>.</p>", sent.Body);
        }

        #region Harness

        /// <summary>
        /// The notification and outbox services as <c>AddSpiderly</c> wires them, with the login code routed to Email, over
        /// a SQLite file. By hand, as Spiderly.Shared.Tests' OutboxHarness does: <c>AddSpiderly</c>'s context is
        /// PostgreSQL's, and the route it adds is pinned by LoginVerificationEmailRegistrationTests.
        /// </summary>
        private sealed class Harness : IAsyncDisposable
        {
            private const string ValidKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            private readonly string _path = Path.Combine(Path.GetTempPath(), $"spiderly-login-code-{Guid.NewGuid():N}.db");
            private readonly ServiceProvider _services;
            private bool _started;

            public Harness()
            {
                string connectionString = new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString();

                JwtAuthManager = new JwtAuthManagerService(
                    new InMemoryTokenStorage<RefreshTokenDTO>(
                        new Dictionary<string, Func<RefreshTokenDTO, string?>> { { RefreshTokenDTO.UserIdIndex, t => t.UserId.ToString() } }),
                    new InMemoryTokenStorage<LoginVerificationTokenDTO>(
                        new Dictionary<string, Func<LoginVerificationTokenDTO, string?>> { { LoginVerificationTokenDTO.EmailIndex, t => t.Email } }),
                    new PassthroughStringLocalizer(),
                    Options.Create(new JwtOptions { JwtKey = ValidKey, JwtIssuer = "https://test-issuer", JwtAudience = "https://test-audience" }),
                    Options.Create(new AuthPolicyOptions()),
                    TimeProvider.System);

                ServiceCollection services = new();
                services.AddLogging();
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(Options.Create(new OutboxOptions()));
                services.AddSingleton(Options.Create(new NotificationOptions()));
                services.AddSingleton<IEmailingService>(Emailing);
                services.AddSingleton<IBackgroundJobClient, UnusedBackgroundJobClient>();
                services.AddSingleton<OutboxInstantSender<TestOutboxMessage>>();
                services.AddSingleton<OutboxCommitInterceptor<TestOutboxMessage>>();
                services.AddDbContext<IApplicationDbContext, LoginDbContext>((sp, o) => o
                    .UseSqlite(connectionString)
                    .AddInterceptors(sp.GetRequiredService<OutboxCommitInterceptor<TestOutboxMessage>>()));

                NotificationRoutingMap routes = new(new Dictionary<Type, List<string>>
                {
                    [typeof(LoginVerificationEmailNotification)] = [EmailChannel.ChannelCode],
                });
                services.AddSingleton(routes);
                services.AddSingleton(new CodeTypeRegistry<INotification>(routes.Routes.Keys));
                services.AddScoped<INotificationRouter, DefaultNotificationRouter>();
                services.AddScoped<INotificationChannel, EmailChannel>();
                services.AddScoped<NotificationDeliveryExecutor>();
                services.AddScoped<INotifier, Notifier>();
                services.AddScoped<IOutboxHandler, NotificationOutboxHandler>();
                services.AddScoped<IOutbox, Outbox<TestOutboxMessage>>();
                services.AddScoped<OutboxMessageSender<TestOutboxMessage>>();
                services.AddScoped<OutboxDispatcherJob<TestOutboxMessage>>();
                _services = services.BuildServiceProvider();

                using IServiceScope scope = _services.CreateScope();
                ((DbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()).Database.EnsureCreated();
            }

            public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));

            public RecordingEmailingService Emailing { get; } = new();

            /// <summary>Started only by a test that reads the send right after the commit; the others send by the sweep.</summary>
            public async Task StartInstantSenderAsync()
            {
                await _services.GetRequiredService<OutboxInstantSender<TestOutboxMessage>>().StartAsync(CancellationToken.None);
                _started = true;
            }

            /// <summary>Waits until the message is sent, or fails after 10 s.</summary>
            public async Task<TestOutboxMessage> WaitUntilSentAsync()
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
                while (true)
                {
                    TestOutboxMessage message = (await ReadMessagesAsync()).Single();
                    if (message.DispatchedAt != null)
                        return message;
                    await Task.Delay(20, timeout.Token);
                }
            }

            public JwtAuthManagerService JwtAuthManager { get; }

            public async Task<SendLoginVerificationEmailResultDTO> RequestCodeAsync()
            {
                using IServiceScope scope = _services.CreateScope();
                IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                AppSecurityService sut = new(
                    context,
                    JwtAuthManager,
                    Emailing,
                    scope.ServiceProvider.GetRequiredService<INotifier>(),
                    new NoIpAuthenticationService(context),
                    new ProductionEnvironment(),
                    new PassthroughStringLocalizer(),
                    Options.Create(new AuthPolicyOptions()),
                    new EphemeralDataProtectionProvider(),
                    Options.Create(new Shared.Settings()),
                    TimeProvider.System);

                return await sut.SendLoginVerificationEmail(new LoginDTO { Email = Email, BrowserId = BrowserId });
            }

            /// <summary>The code as the customer would read it out of the mail: the store is keyed by it.</summary>
            public async Task<string> ReadIssuedCodeAsync()
                => (await JwtAuthManager.GetUsersLoginVerificationTokensReadOnlyDictionaryAsync()).Single().Key;

            public async Task<List<TestOutboxMessage>> ReadMessagesAsync()
            {
                using IServiceScope scope = _services.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()
                    .DbSet<TestOutboxMessage>().AsNoTracking().ToListAsync();
            }

            public async Task SweepAsync()
            {
                using IServiceScope scope = _services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<OutboxDispatcherJob<TestOutboxMessage>>().ProcessAsync();
            }

            public async ValueTask DisposeAsync()
            {
                if (_started)
                    await _services.GetRequiredService<OutboxInstantSender<TestOutboxMessage>>().StopAsync(CancellationToken.None);
                await _services.DisposeAsync();
                File.Delete(_path);
            }
        }

        /// <summary>An app's own login mail, as a consumer overrides it.</summary>
        private sealed class AppSecurityService(
            IApplicationDbContext context,
            IJwtAuthManager jwtAuthManager,
            IEmailingService emailingService,
            INotifier notifier,
            AuthenticationService authenticationService,
            IWebHostEnvironment environment,
            IStringLocalizer localizer,
            IOptions<AuthPolicyOptions> authPolicyOptions,
            IDataProtectionProvider dataProtectionProvider,
            IOptions<Shared.Settings> sharedSettings,
            TimeProvider timeProvider)
            : SecurityServiceBase<LoginUser, LoginUserExternalLogin>(
                context, jwtAuthManager, emailingService, notifier, authenticationService, environment,
                localizer, authPolicyOptions, externalAuthProviderRegistry: null!,
                externalAuthCodeFlow: null!, dataProtectionProvider, sharedSettings, timeProvider)
        {
            public override EmailVerifyUIDTO CreateLoginEmailTemplate(string verificationCode) => new()
            {
                Subject = $"Tvoj kod: {verificationCode}",
                Body = $"<p>Kod za prijavu je <b>{verificationCode}</b>.</p>",
            };
        }

        private sealed record SentEmail(string Recipient, string Subject, string Body);

        /// <summary>Configured, so the login takes the real send branch; <see cref="Fail"/> makes each send throw, as a Brevo 500 does.</summary>
        private sealed class RecordingEmailingService : IEmailingService
        {
            public bool Fail { get; set; }

            public List<SentEmail> Sent { get; } = [];

            public bool IsConfigured() => true;

            public Task<EmailSendResult> SendEmailWithResultAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment>? attachments = null, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null)
            {
                if (Fail)
                    throw new HttpRequestException("Brevo API unexpected status: 500");
                Sent.Add(new SentEmail(recipient, subject, body));
                return Task.FromResult(new EmailSendResult(recipient, messageId: "<message@brevo>"));
            }

            public Task SendEmailAsync(string recipient, string subject, string body, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null) => throw new NotSupportedException();
            public Task SendEmailAsync(string recipient, string subject, string body, IEnumerable<EmailAttachment> attachments, EmailSender? from = null, EmailSender? replyTo = null, IEnumerable<string>? cc = null) => throw new NotSupportedException();
            public Task SendEmailAsync(List<string> recipients, string subject, string body) => throw new NotSupportedException();
            public Task SendEmailFromBackgroundJobAsync(string recipient, string subject, string body) => throw new NotSupportedException();
        }

        /// <summary>The notifier takes it for FireNow notifications; the login code is an Outbox one.</summary>
        private sealed class UnusedBackgroundJobClient : IBackgroundJobClient
        {
            public string Create(Job job, IState state) => throw new NotSupportedException();
            public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
        }

        /// <summary>Only <c>GetIPAddress</c> is on this path, and it has no HTTP context to read.</summary>
        private sealed class NoIpAuthenticationService(IApplicationDbContext context) : AuthenticationService(
            httpContextAccessor: null!,
            principalAccessor: null!,
            context,
            new PassthroughStringLocalizer(),
            Options.Create(new AuthPolicyOptions()),
            Options.Create(new TokenKeyOptions()),
            cookieManager: null!,
            principalIdentity: null!)
        {
            public override string? GetIPAddress() => null;
        }

        private sealed class ProductionEnvironment : IWebHostEnvironment
        {
            public string EnvironmentName { get; set; } = "Production";
            public string ApplicationName { get; set; } = nameof(LoginVerificationEmailOutboxTests);
            public string WebRootPath { get; set; } = string.Empty;
            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
            public string ContentRootPath { get; set; } = string.Empty;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        private sealed class LoginUser : IUser
        {
            public long Id { get; set; }
            public int Version { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime ModifiedAt { get; set; }
            public bool? IsDisabled { get; set; }
            public string Email { get; set; } = null!;

            [System.ComponentModel.DataAnnotations.Schema.NotMapped]
            public IReadOnlyCollection<IRole> Roles => Array.Empty<IRole>();
        }

        private sealed class LoginUserExternalLogin : IUserExternalLogin
        {
            public long UserId { get; set; }
            public string Provider { get; set; } = null!;
            public string ProviderKey { get; set; } = null!;
        }

        public sealed class TestOutboxMessage : IOutboxMessage
        {
            public long Id { get; set; }
            public DateTime CreatedAt { get; set; }
            public string HandlerCode { get; set; } = "";
            public string Payload { get; set; } = "";
            public DateTime? DispatchedAt { get; set; }
            public int AttemptCount { get; set; }
            public DateTime? LastAttemptedAt { get; set; }
            public string? LastError { get; set; }
            public DateTime? NextAttemptAt { get; set; }
            public DateTime? LeasedUntil { get; set; }
            public long? DismissedByUserId { get; set; }
        }

        private sealed class LoginDbContext(DbContextOptions<LoginDbContext> options) : DbContext(options), IApplicationDbContext
        {
            public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<LoginUser>();
                modelBuilder.Entity<TestOutboxMessage>();
                modelBuilder.Entity<LoginUserExternalLogin>().HasKey(x => new { x.Provider, x.ProviderKey });
            }
        }

        #endregion
    }
}
