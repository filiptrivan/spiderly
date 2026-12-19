using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Globalization;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Sets the request culture from the builder's culture codes.
    /// </summary>
    public static class LocalizationStartupExtensions
    {
        public static void SpiderlyConfigureCulture(this IServiceCollection services, SpiderlyBuilder builder)
        {
            CultureInfo[] supportedCultures = builder.SupportedCultures
                .Select(c => new CultureInfo(c))
                .ToArray();

            services.Configure<RequestLocalizationOptions>(options =>
            {
                options.DefaultRequestCulture = new RequestCulture(builder.CultureCode);
                options.SupportedCultures = supportedCultures;
                options.SupportedUICultures = supportedCultures;
            });
        }

        public static void SpiderlyConfigureLocalization(this IApplicationBuilder app)
        {
            RequestLocalizationOptions localizationOptions = app.ApplicationServices
                .GetRequiredService<IOptions<RequestLocalizationOptions>>().Value;

            app.UseRequestLocalization(localizationOptions);
        }
    }
}
