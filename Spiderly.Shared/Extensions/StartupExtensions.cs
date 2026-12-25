using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Enums;
using Spiderly.Shared.Excel;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;
using Spiderly.Shared.Outbox;
using Spiderly.Shared.Security;
using Spiderly.Shared.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Spiderly.Shared.Extensions
{
    public static class StartupExtensions
    {
        #region ConfigureServices

        /// <summary>
        /// Registers Spiderly framework services using a modular builder pattern.
        /// Only the features you opt in to via the builder are registered.
        /// File storage adapters are not configured here — they are selected per blob property
        /// via <see cref="Spiderly.Shared.Attributes.Entity.StorageAttribute"/> subclasses, and
        /// the consumer registers each implementation class it references in DI directly.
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
        public static SpiderlyBuilder AddSpiderly<TDbContext>(
            this IServiceCollection services,
            IConfiguration configuration,
            Action<SpiderlyBuilder> configure
        )
            where TDbContext : DbContext, IApplicationDbContext
        {
            SpiderlyBuilder builder = new(services, configuration);
            configure(builder);

            if (!builder.DbProviderSet)
            {
                throw new InvalidOperationException(
                    "A database provider must be configured. Call UsePostgreSQL() or UseSQLServer() inside the AddSpiderly configuration.");
            }

            // SecurityServiceBase takes INotifier, so authentication brings the notifier with it. The outbox cannot come
            // the same way: AddOutbox<TOutbox> names the app's own entity, so its absence fails at boot.
            if (builder.AuthenticationEnabled && !builder.NotificationsEnabled)
                builder.AddNotifications(_ => { });

            if (builder.AuthenticationEnabled && builder.EmailingEnabled && !builder.OutboxEnabled)
            {
                throw new InvalidOperationException(
                    "Authentication with emailing sends the login code mail through the outbox. Call AddOutbox<TOutbox>() inside the AddSpiderly configuration as well.");
            }

            IConfigurationSection section = configuration.GetSection(Settings.ConfigurationSection);
            services.SpiderlyBindOptions(section, builder);

            // Composition-time-only values (connection string, rate-limit/proxy tuning) plus the Email
            // snapshot the Brevo HttpClient setup needs before the container is built. JWT/auth options are
            // consumed via IOptions<T> inside SpiderlyAddAuthentication, so no local snapshot is needed.
            Settings settings = section.Get<Settings>() ?? new();
            EmailOptions email = section.Get<EmailOptions>() ?? new();

            // Core (always registered)
            services.AddSingleton<CookieManager>();

            // The app's clock, which Spiderly's stamps and expiry checks read. TryAdd, as ASP.NET Core's
            // AddAuthentication does: a clock the app or a test registered before AddSpiderly is kept, and one
            // registered after it wins resolution anyway.
            services.TryAddSingleton(TimeProvider.System);

            // Empty-safe principal registry, built from any AddSpiderlyPrincipal<T>() registrations (none →
            // resolves to nothing). Registered unconditionally so authorization resolves even if a consumer
            // wires authz services without enabling the full authentication module. TryAdd lets a consumer
            // override it with a custom implementation.
            services.TryAddSingleton<IPrincipalRegistry, PrincipalRegistry>();

            // Splits the two identity questions ("who is calling" vs "which person") so a machine principal
            // can never be read as a user id. Singleton: pure, holds only the registry.
            services.TryAddSingleton<PrincipalIdentity>();

            // Transport-agnostic current-principal accessor. Singleton: the per-flow value lives in an
            // AsyncLocal, not the instance (mirrors IHttpContextAccessor). Falls back to the ambient HTTP
            // request when nothing is pushed, so HTTP apps work without extra wiring; background-job filters
            // and tests push an explicit principal. TryAdd lets a consumer override with a custom accessor.
            services.TryAddSingleton<ISpiderlyPrincipalAccessor, SpiderlyPrincipalAccessor>();

            services.AddExceptionHandler<SpiderlyExceptionHandler>();
            services.AddProblemDetails(); // Required alongside AddExceptionHandler<T> so UseExceptionHandler() passes its options check
            services.AddMemoryCache();
            services.AddHttpContextAccessor();
            services.AddHttpClient();
            services.AddCors();
            services.SpiderlyConfigureCulture(builder); // Must be before AddControllers
            services.SpiderlyAddControllers();
            services.SpiderlyAddDbContext<TDbContext>(builder.DbProvider, settings.ConnectionString);

            // Optional modules
            if (builder.AuthenticationEnabled)
            {
                services.SpiderlyAddAuthenticationModule();
            }

            if (builder.ExcelEnabled)
            {
                services.AddTransient<ExcelService>();
            }

            if (builder.EmailingEnabled)
            {
                services.AddTransient(typeof(IEmailingService), builder.EmailingServiceType!); // Set by every builder method that sets EmailingEnabled

                if (builder.BrevoHttpClientEnabled)
                {
                    services.SpiderlyAddBrevoHttpClient(email);
                }
            }

            if (builder.SwaggerEnabled)
            {
                services.SpiderlyAddSwaggerGen(builder.SwaggerConfigure);
            }

            if (builder.RateLimitingEnabled)
            {
                services.SpiderlyAddRateLimiters(settings);
            }

            if (builder.ForwardedHeadersEnabled)
            {
                services.SpiderlyAddForwardedHeaders(settings);
            }

            if (builder.OutboxEnabled)
            {
                services.SpiderlyAddOutbox(builder.OutboxEntityType!); // Set by AddOutbox<TOutbox>(), which sets OutboxEnabled
            }

            if (builder.MediaStoreEnabled)
            {
                // Both types are set by AddMediaStore<TUploadRecord, TAddressHolders>(), which sets MediaStoreEnabled.
                services.SpiderlyAddMediaStore(builder.UploadRecordType!, builder.MediaAddressHoldersType!, builder.MediaStoreConfigure);
            }

            if (builder.NotificationsEnabled)
            {
                services.SpiderlyAddNotifications(builder);
            }

            if (builder.IntegrationEventsEnabled)
            {
                if (!builder.OutboxEnabled)
                    throw new InvalidOperationException(
                        "AddIntegrationEvents() requires the transactional outbox — call AddOutbox<TOutbox>() as well (integration events ride the outbox).");

                services.SpiderlyAddIntegrationEvents(builder.OutboxEntityType!, builder.IntegrationEventTypes); // OutboxEntityType: set by AddOutbox<TOutbox>(), checked just above
            }

            if (builder.JobsEnabled)
            {
                SpiderlyJobRegistration.AddJobs(services, builder.JobAssemblies);
            }

            if (builder.LocalizerType != null)
            {
                services.AddSingleton(typeof(IStringLocalizer), builder.LocalizerType);
            }
            else if (builder.TranslationsEnabled)
            {
                services.AddSingleton<IStringLocalizer, Localization.JsonStringLocalizer>();
            }
            else
            {
                services.AddSingleton<IStringLocalizer, Localization.PassthroughStringLocalizer>();
            }

            return builder;
        }

        public static void SpiderlyAddControllers(this IServiceCollection services)
        {
            services
                .AddControllers(options =>
                {
                    // Under <Nullable>enable</Nullable>, MVC makes every non-nullable reference-typed
                    // property implicitly [Required] and 400s when a client sends null for it — so an NRT
                    // annotation, which is a compile-time assertion, would silently change what the API
                    // accepts. In Spiderly requiredness comes from [Required] and is enforced by the
                    // generated FluentValidation rules, which return 422 + ApiErrorDTO.fieldErrors that the
                    // admin renders per field; an implicit model-state 400 bypasses that layer and produces
                    // an error shape no client can display.
                    //
                    // Not hypothetical: enabling NRT in the init scaffold made the admin data-table's own
                    // request fail, because it posts "multiSortMeta": null and FilterDTO.MultiSortMeta is a
                    // non-nullable List<FilterSortMetaDTO>.
                    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;

                    // Why parameters get the rule back: RequiredStringParameterMetadataProvider.
                    options.ModelMetadataDetailsProviders.Add(new RequiredStringParameterMetadataProvider());
                })
                .AddJsonOptions(options =>
                {
                    options.JsonSerializerOptions.PropertyNameCaseInsensitive = false;
                    options.JsonSerializerOptions.Converters.Add(new JsonDateTimeConverter());
                });
        }

        public static void SpiderlyAddDbContext<TDbContext>(this IServiceCollection services, DbProviderCodes dbProvider, string connectionString) where TDbContext : DbContext, IApplicationDbContext
        {
            services.AddDbContext<IApplicationDbContext, TDbContext>((sp, options) =>
            {
                options.UseLazyLoadingProxies();

                if (dbProvider == DbProviderCodes.SQLServer)
                {
                    options.UseSqlServer(connectionString);
                }
                else if (dbProvider == DbProviderCodes.PostgreSQL)
                {
                    options.UseNpgsql(connectionString);
                }

                // Any framework- or consumer-registered SaveChanges interceptors (e.g. the integration-event
                // harvester). Empty — and a no-op — for apps that register none.
                options.AddInterceptors(sp.GetServices<ISaveChangesInterceptor>());
            });
        }

        /// <summary>
        /// Registers a named <c>"Brevo"</c> HttpClient pre-configured with the Brevo API base address
        /// and the API key from the bound Spiderly.Shared settings. A call times out after 10 s, far inside the outbox
        /// handler's timeout (<see cref="OutboxMessageSender{TOutbox}.HandlerTimeout"/>), so a hung Brevo fails one try
        /// and the outbox retries it, never .NET's 100 s default.
        /// </summary>
        public static void SpiderlyAddBrevoHttpClient(this IServiceCollection services, EmailOptions email)
        {
            services.AddHttpClient("Brevo", client =>
            {
                client.BaseAddress = new Uri("https://api.brevo.com/v3/");
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Add("api-key", email.BrevoApiKey);
            });
        }

        #endregion

        #region Configure

        public static void SpiderlyConfigureExceptionHandling(this IApplicationBuilder app)
        {
            app.UseExceptionHandler();
        }

        /// <summary>
        /// Registers the global Hangfire filter that carries the current principal into background jobs: it
        /// captures the enqueuing principal (when one is authenticated) and restores it for the duration of job
        /// execution via <see cref="ISpiderlyPrincipalAccessor"/>, defaulting to
        /// <see cref="Authorization.SpiderlyPrincipal.System"/> for recurring / scheduler-enqueued jobs. Call in
        /// the Configure phase (after the DI container is built). Only the principal id and kind travel with the
        /// job — never tokens; background work carries attribution, not re-authorization.
        /// <example>
        /// <code>
        /// app.SpiderlyUseHangfirePrincipalFilter();
        /// </code>
        /// </example>
        /// </summary>
        /// <param name="app">The application builder (Configure phase); the filter is registered globally via Hangfire.</param>
        public static void SpiderlyUseHangfirePrincipalFilter(this IApplicationBuilder app)
        {
            IServiceProvider services = app.ApplicationServices;
            GlobalJobFilters.Filters.Add(new HangfirePrincipalFilter(services.GetRequiredService<ISpiderlyPrincipalAccessor>()));
        }

        #endregion

    }
}
