using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Enums;
using Spiderly.Shared.Excel;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;
using Spiderly.Shared.Notifications;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Configures which Spiderly features to enable.
    /// Use <c>Use*</c> for infrastructure choices (database provider, culture)
    /// and <c>Add*</c> for feature registration (auth, emailing, etc.).
    /// File storage is selected per-property via <see cref="Spiderly.Shared.Attributes.Entity.StorageAttribute"/>
    /// subclasses (<c>[DiskStorage]</c>, <c>[S3PublicStorage]</c>, <c>[S3PrivateStorage]</c>, or your own
    /// custom subclass); register the implementation classes you reference in your DI container directly
    /// (e.g. <c>services.AddTransient&lt;S3PublicStorageService&gt;()</c>).
    /// <example>
    /// <code>
    /// services.AddSpiderly&lt;MyDbContext&gt;(spiderly =&gt;
    /// {
    ///     spiderly.UsePostgreSQL();
    ///     spiderly.UseCulture("sr-Latn-RS");
    ///     spiderly.AddAuthentication();
    ///     spiderly.AddTokenStorage();
    ///     spiderly.AddExcel();
    ///     spiderly.AddBrevoEmailing();
    ///     spiderly.AddSwagger();
    ///     spiderly.AddRateLimiting();
    /// });
    /// </code>
    /// </example>
    /// </summary>
    public class SpiderlyBuilder
    {
        public IServiceCollection Services { get; }

        /// <summary>Application configuration, used to bind the Spiderly settings sections.</summary>
        public IConfiguration Configuration { get; }

        internal DbProviderCodes DbProvider { get; private set; }
        internal bool DbProviderSet { get; private set; }
        internal string CultureCode { get; private set; } = "en";
        internal List<string> SupportedCultures { get; private set; } = new() { "en" };
        internal bool TranslationsEnabled { get; private set; }
        internal Type? LocalizerType { get; private set; }

        internal bool AuthenticationEnabled { get; private set; }
        internal bool ExcelEnabled { get; private set; }
        internal bool SwaggerEnabled { get; private set; }
        internal Action<SwaggerGenOptions>? SwaggerConfigure { get; private set; }
        internal bool RateLimitingEnabled { get; private set; }
        internal bool ForwardedHeadersEnabled { get; private set; }

        internal bool EmailingEnabled { get; private set; }
        internal Type? EmailingServiceType { get; private set; }
        internal bool BrevoHttpClientEnabled { get; private set; }

        internal bool OutboxEnabled { get; private set; }
        internal Type? OutboxEntityType { get; private set; }

        internal bool MediaStoreEnabled { get; private set; }
        internal Type? UploadRecordType { get; private set; }
        internal Type? MediaAddressHoldersType { get; private set; }
        internal Action<MediaStoreOptions>? MediaStoreConfigure { get; private set; }

        internal bool NotificationsEnabled { get; private set; }
        internal NotificationRoutingBuilder? NotificationRouting { get; private set; }

        internal bool IntegrationEventsEnabled { get; private set; }
        internal List<Type> IntegrationEventTypes { get; private set; } = new();

        internal bool JobsEnabled { get; private set; }
        internal List<Assembly> JobAssemblies { get; private set; } = new();

        internal SpiderlyBuilder(IServiceCollection services, IConfiguration configuration)
        {
            Services = services;
            Configuration = configuration;
        }

        /// <summary>
        /// Configures the application to use PostgreSQL as the database provider.
        /// </summary>
        public SpiderlyBuilder UsePostgreSQL()
        {
            DbProvider = DbProviderCodes.PostgreSQL;
            DbProviderSet = true;
            return this;
        }

        /// <summary>
        /// Configures the application to use SQL Server as the database provider.
        /// </summary>
        public SpiderlyBuilder UseSQLServer()
        {
            DbProvider = DbProviderCodes.SQLServer;
            DbProviderSet = true;
            return this;
        }

        /// <summary>
        /// Sets the default culture and optionally additional supported cultures.
        /// When multiple cultures are provided, per-request culture resolution is enabled
        /// via Accept-Language header, query string (?culture=X), or cookie.
        /// <example>
        /// <code>
        /// // Single language:
        /// spiderly.UseCulture("sr-Latn-RS");
        ///
        /// // Multi-language:
        /// spiderly.UseCulture("sr-Latn-RS", "en");
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder UseCulture(string defaultCulture, params string[] additionalCultures)
        {
            CultureCode = defaultCulture;
            SupportedCultures = new List<string> { defaultCulture };
            SupportedCultures.AddRange(additionalCultures);
            return this;
        }

        /// <summary>
        /// Registers a custom <see cref="IStringLocalizer"/> implementation.
        /// The DI container resolves constructor dependencies automatically.
        /// <example>
        /// <code>
        /// spiderly.UseTranslations&lt;MyDatabaseLocalizer&gt;();
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder UseTranslations<TLocalizer>()
            where TLocalizer : class, IStringLocalizer
        {
            LocalizerType = typeof(TLocalizer);
            return this;
        }

        /// <summary>
        /// Registers the built-in JSON file-based localizer.
        /// Loads all {culture}.json files from the <c>Translations</c> directory under <see cref="AppContext.BaseDirectory"/>.
        /// <example>
        /// <code>
        /// spiderly.UseTranslations();
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder UseTranslations()
        {
            TranslationsEnabled = true;
            return this;
        }

        /// <summary>
        /// Enables JWT-based authentication and the <c>[AuthGuard(...)]</c> authorization policy.
        /// You still need to register your security services inside the builder configuration: <c>AuthenticationService</c>,
        /// <c>SecurityServiceBase&lt;TUser&gt;</c>, <c>IJwtAuthManager</c>, the principal kinds via
        /// <c>services.AddSpiderlyPrincipal&lt;TPrincipal&gt;(...)</c>, and — required for <c>[AuthGuard(...)]</c> —
        /// <c>services.AddSpiderlyAuthorization&lt;TAuthorizationService&gt;()</c> (it registers the handler that satisfies
        /// the permission policy and forwards <c>AuthorizationServiceBase</c> to your authorization service); also call
        /// <c>spiderly.AddTokenStorage()</c>. If <c>AddSpiderlyAuthorization</c> is missing the app fails loud at startup
        /// (<see cref="Spiderly.Shared.Authorization.PermissionHandlerRegistrationGuard"/>) instead of returning 403 from
        /// every permission-gated endpoint.
        /// </summary>
        public SpiderlyBuilder AddAuthentication()
        {
            AuthenticationEnabled = true;
            return this;
        }

        /// <summary>
        /// Enables Excel export functionality via <see cref="ExcelService"/>.
        /// </summary>
        public SpiderlyBuilder AddExcel()
        {
            ExcelEnabled = true;
            return this;
        }

        /// <summary>
        /// Registers the specified type as the <see cref="IEmailingService"/> implementation.
        /// </summary>
        public SpiderlyBuilder AddEmailing<TEmailingService>()
            where TEmailingService : class, IEmailingService
        {
            EmailingEnabled = true;
            EmailingServiceType = typeof(TEmailingService);
            BrevoHttpClientEnabled = false;
            return this;
        }

        /// <summary>
        /// Registers <see cref="BrevoEmailingService"/> as <see cref="IEmailingService"/>
        /// and configures the named "Brevo" HttpClient with the API key from settings.
        /// </summary>
        public SpiderlyBuilder AddBrevoEmailing()
        {
            EmailingEnabled = true;
            EmailingServiceType = typeof(BrevoEmailingService);
            BrevoHttpClientEnabled = true;
            return this;
        }

        /// <summary>
        /// Enables the transactional outbox over the consumer's scaffolded outbox entity
        /// <typeparamref name="TOutbox"/> (a <c>[SpiderlyEntity]</c> implementing <see cref="IOutboxMessage"/>).
        /// Registers <see cref="IOutbox"/>, the send right after each commit (<see cref="Outbox.OutboxInstantSender{TOutbox}"/>,
        /// a hosted service) and the three outbox jobs (the dispatcher sweep as the backstop, retention, health); schedule
        /// the jobs in the Configure phase with <c>app.SpiderlyUseOutboxRecurringJob&lt;TOutbox&gt;()</c>. Register one <see cref="IOutboxHandler"/>
        /// per <see cref="IOutboxMessage.HandlerCode"/> you enqueue.
        /// <example>
        /// <code>
        /// spiderly.AddOutbox&lt;OutboxMessage&gt;();
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder AddOutbox<TOutbox>()
            where TOutbox : class, IOutboxMessage, new()
        {
            OutboxEnabled = true;
            OutboxEntityType = typeof(TOutbox);
            return this;
        }

        /// <summary>
        /// Enables the media store (<see cref="IMediaStore"/>) over the app's Upload record entity
        /// <typeparamref name="TUploadRecord"/> (a <c>[SpiderlyEntity]</c> implementing <see cref="IUploadRecord"/>) and its
        /// holders function <typeparamref name="TAddressHolders"/>, which every delete asks first. The two come in one
        /// call, since a sweep without a holders function could delete a file a page shows. <paramref name="configure"/>
        /// sets the app's values (<see cref="MediaStoreOptions"/>): the Upload rule, the size limits and each bucket's
        /// wait. Spiderly holds no default for them. Schedule the nightly sweep in the Configure phase with
        /// <c>app.SpiderlyUseMediaSweepRecurringJob()</c>.
        /// <example>
        /// <code>
        /// spiderly.AddMediaStore&lt;UploadRecord, AddressHolders&gt;(media =&gt;
        /// {
        ///     media.MaxImagePixels = 64_000_000;
        ///     media.MaxImageBytes = 16_000_000;
        ///     media.SetWait&lt;S3PublicStorageService&gt;(TimeSpan.FromDays(30));
        /// });
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder AddMediaStore<TUploadRecord, TAddressHolders>(Action<MediaStoreOptions>? configure = null)
            where TUploadRecord : class, IUploadRecord, new()
            where TAddressHolders : class, IMediaAddressHolders
        {
            MediaStoreEnabled = true;
            UploadRecordType = typeof(TUploadRecord);
            MediaAddressHoldersType = typeof(TAddressHolders);
            MediaStoreConfigure = configure;
            return this;
        }

        /// <summary>
        /// Enables the notification framework and configures routing (which channels each notification type uses).
        /// The routing map is entirely the app's: notifications are for business facts (order shipped, account
        /// approved, …) — operational telemetry (errors, security events, failed jobs) belongs in logs and the
        /// app's error tracker, not here. Register channels (the built-in Email channel is registered automatically
        /// when emailing is enabled; add others with <c>services.AddScoped&lt;INotificationChannel, MyChannel&gt;()</c>)
        /// and, for dynamic recipients, an <see cref="INotificationRecipientResolver"/>. <c>Outbox</c>-level
        /// notifications also require <c>AddOutbox</c>.
        /// <example>
        /// <code>
        /// spiderly.AddNotifications(r => r
        ///     .Route&lt;OrderShippedNotification&gt;().To("Email").To("Telegram"));
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder AddNotifications(Action<NotificationRoutingBuilder> configure)
        {
            NotificationRoutingBuilder routingBuilder = new();
            configure?.Invoke(routingBuilder);
            NotificationRouting = routingBuilder;
            NotificationsEnabled = true;
            return this;
        }

        /// <summary>
        /// Enables the integration-event bus: aggregates raise <see cref="IIntegrationEvent"/>s (via
        /// <see cref="IHasIntegrationEvents.RaiseIntegrationEvent"/>), which are harvested into the transactional
        /// outbox at <c>SaveChanges</c> and, after commit, fanned out to every registered
        /// <see cref="IIntegrationEventHandler"/>. Requires <c>AddOutbox&lt;TOutbox&gt;()</c> — events ride the
        /// outbox. Register handlers with <c>services.AddScoped&lt;IIntegrationEventHandler, MyHandler&gt;()</c>.
        /// <para>Pass your event types explicitly — each must carry <c>[OutboxCode]</c>. They become the delivery-side
        /// <c>CodeTypeRegistry&lt;IIntegrationEvent&gt;</c> (no assembly scanning; the producer reads the code off the
        /// type). Facts with no aggregate write can be staged via <see cref="IIntegrationEventPublisher"/>.</para>
        /// <example>
        /// <code>
        /// spiderly.AddOutbox&lt;OutboxMessage&gt;();
        /// spiderly.AddIntegrationEvents(typeof(OrderCreated), typeof(OrderShipped));
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder AddIntegrationEvents(params Type[] eventTypes)
        {
            IntegrationEventsEnabled = true;
            IntegrationEventTypes = eventTypes.Distinct().ToList();
            return this;
        }

        /// <summary>
        /// Has the container build every Hangfire job. Registers each class implementing <see cref="ISpiderlyJob"/> in
        /// <paramref name="assemblies"/> as a scoped service (one instance per job run, in the scope Hangfire opens for
        /// it), and replaces Hangfire.NetCore's job activator with <see cref="SpiderlyJobActivator"/>, which builds only
        /// registered jobs. A host that validates its service graph at boot (<c>ValidateOnBuild</c>) then judges every
        /// job's constructor before the first job runs. Schedule with the typed
        /// <see cref="SpiderlyJobSchedulingExtensions"/> methods, which accept only a marked job. Spiderly's own jobs are
        /// registered by the features that schedule them, whatever assemblies are passed here. Works whether
        /// <c>services.AddHangfire(...)</c> runs before or after <c>AddSpiderly</c>; it replaces any
        /// <c>JobActivator</c> registered before it, so an app that wants its own activator registers it after
        /// <c>AddSpiderly</c>. Calling it again adds assemblies to the earlier call's.
        /// <example>
        /// <code>
        /// spiderly.AddJobs(typeof(Startup).Assembly, typeof(InvoiceExportJob).Assembly);
        /// </code>
        /// </example>
        /// </summary>
        /// <param name="assemblies">The assemblies to scan for <see cref="ISpiderlyJob"/> classes.</param>
        public SpiderlyBuilder AddJobs(params Assembly[] assemblies)
        {
            JobsEnabled = true;
            // Added to, never replaced: a later call that dropped an earlier call's assemblies would leave their
            // jobs unregistered, refused when they run instead of at boot.
            JobAssemblies = JobAssemblies.Union(assemblies).ToList();
            return this;
        }

        /// <summary>
        /// Enables Swagger/OpenAPI documentation generation.
        /// <example>
        /// <code>
        /// // Make the published spec agree with the C#: a non-nullable member becomes `required` /
        /// // `nullable: false` instead of optional-and-nullable. This NARROWS your contract and
        /// // regenerates every consumer's typed client — ship it as its own deploy.
        /// spiderly.AddSwagger(options =&gt; options.SupportNonNullableReferenceTypes());
        /// </code>
        /// </example>
        /// </summary>
        /// <param name="configure">
        /// Applied after Spiderly's defaults, so it observes them.
        /// </param>
        public SpiderlyBuilder AddSwagger(Action<SwaggerGenOptions>? configure = null)
        {
            SwaggerEnabled = true;
            SwaggerConfigure = configure;
            return this;
        }

        /// <summary>
        /// Enables rate limiting middleware with a default sliding window limiter.
        /// </summary>
        public SpiderlyBuilder AddRateLimiting()
        {
            RateLimitingEnabled = true;
            return this;
        }

        /// <summary>
        /// Enables ForwardedHeaders middleware for correct client IP detection behind reverse proxies.
        /// Trusted proxy networks default to RFC 1918 private ranges; override via <c>TrustedProxyNetworks</c> in settings.
        /// <example>
        /// <code>
        /// services.AddSpiderly&lt;MyDbContext&gt;(spiderly =&gt;
        /// {
        ///     spiderly.AddForwardedHeaders();
        /// });
        /// </code>
        /// </example>
        /// </summary>
        public SpiderlyBuilder AddForwardedHeaders()
        {
            ForwardedHeadersEnabled = true;
            return this;
        }
    }
}
