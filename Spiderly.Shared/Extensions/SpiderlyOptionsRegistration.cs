using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Excel;
using Spiderly.Shared.ExternalAuth;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;
using Spiderly.Shared.Security;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Binds the options classes of the Spiderly.Shared section, with the ValidateOnStart guards that fail the boot
    /// on a value a feature the builder enabled needs.
    /// </summary>
    internal static class SpiderlyOptionsRegistration
    {
        // Bind the focused settings classes from the Spiderly.Shared section via the Options pattern.
        // Framework services inject IOptions<T> rather than depending on a global mutable static, and
        // ValidateOnStart fails fast at boot. The signing-key check is conditional: a JWT key is only
        // required when authentication is enabled.
        internal static void SpiderlyBindOptions(this IServiceCollection services, IConfigurationSection section, SpiderlyBuilder builder)
        {
            services.AddOptions<JwtOptions>().Bind(section)
                .Validate(
                    o => !builder.AuthenticationEnabled || !string.IsNullOrWhiteSpace(o.JwtKey),
                    $"Spiderly: '{Settings.ConfigurationSection}:JwtKey' is required when authentication is enabled.")
                .ValidateOnStart();
            services.AddOptions<TokenKeyOptions>().Bind(section).ValidateOnStart();
            services.AddOptions<S3Options>().Bind(section).ValidateOnStart();
            services.AddOptions<EmailOptions>().Bind(section)
                .Validate(
                    o => !builder.EmailingEnabled || !string.IsNullOrWhiteSpace(o.EmailSender?.Email),
                    // Fail loud at boot rather than 500 on the first send. The 'string vs object' note is here
                    // because a string-typed 'EmailSender' silently binds to an empty object (Email == null).
                    $"Spiderly: '{Settings.ConfigurationSection}:EmailSender:Email' is required when emailing is enabled. " +
                    $"'EmailSender' must be an OBJECT (e.g. {{ \"Email\": \"you@example.com\", \"Name\": \"...\" }}), not a string.")
                .ValidateOnStart();
            services.AddOptions<NotificationOptions>().Bind(section).ValidateOnStart();
            // Optional outbox retry tuning, nested under Spiderly.Shared:Outbox. Every value is optional (falls back to
            // the handler's code-declared RetryPolicy / OutboxRetryPolicy.Default); the guard rejects nonsense overrides
            // (e.g. MaxAttempts 0 would dead-letter every row on first failure) loudly at boot rather than silently.
            static bool SaneOutboxRetry(OutboxRetryOptions? r)
                => r == null || ((r.MaxAttempts is null or >= 1) && (r.MaxBackoffMinutes is null or >= 1));
            services.AddOptions<OutboxOptions>().Bind(section.GetSection("Outbox"))
                .Validate(
                    o => o.RetentionDays >= 1 && o.BacklogAgeAlertMinutes >= 1
                         && SaneOutboxRetry(o.Default) && (o.Handlers == null || o.Handlers.Values.All(SaneOutboxRetry)),
                    $"Spiderly: '{Settings.ConfigurationSection}:Outbox' needs RetentionDays >= 1, BacklogAgeAlertMinutes >= 1, and any retry override's MaxAttempts/MaxBackoffMinutes >= 1.")
                .ValidateOnStart();
            services.AddOptions<CookieSettings>().Bind(section).ValidateOnStart();
            services.AddOptions<ExcelOptions>().Bind(section).ValidateOnStart();
            // External-provider config is validated at boot (aggregated) by ExternalProviderOptionsValidator, so a
            // misconfig fails startup rather than lazily from the registry ctor. See docs → "Operational lessons".
            services.AddOptions<ExternalProviderOptions>().Bind(section).ValidateOnStart();
            services.AddSingleton<IValidateOptions<ExternalProviderOptions>, ExternalProviderOptionsValidator>();
            services.AddOptions<Settings>().Bind(section).ValidateOnStart();
        }
    }
}
