using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.IO;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers Swashbuckle with Spiderly's defaults, and serves the spec and its UI.
    /// </summary>
    public static class SwaggerStartupExtensions
    {
        /// <summary>
        /// Registers Swashbuckle with Spiderly's defaults.
        /// </summary>
        /// <param name="configure">
        /// Applied after Spiderly's defaults, so it observes them. The knob most apps want here is
        /// <c>options.SupportNonNullableReferenceTypes()</c>, which makes the OpenAPI spec reflect C#
        /// nullability: a non-nullable reference-typed member becomes <c>required</c> and
        /// <c>nullable: false</c> instead of optional-and-nullable. That is a WIRE-CONTRACT tightening
        /// which regenerates every consumer's typed client, so Spiderly does not turn it on for you —
        /// schedule it as its own deploy rather than inheriting it from a framework upgrade.
        /// <para>
        /// It is a no-op for a nullable-oblivious app: Swashbuckle reads runtime <c>NullabilityInfo</c>,
        /// and generated code for such a consumer is emitted under <c>#nullable disable</c>, which
        /// reports Unknown and is treated as nullable. So the tightening arrives only once the app is on
        /// <c>&lt;Nullable&gt;enable&lt;/Nullable&gt;</c> AND opts in.
        /// </para>
        /// </param>
        public static void SpiderlyAddSwaggerGen(this IServiceCollection services, Action<SwaggerGenOptions>? configure = null)
        {
            services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "WebAPI",
                    Version = "v1"
                });

                options.DocumentFilter<ErrorResponseFilter>();

                string basePath = AppContext.BaseDirectory;
                foreach (string xmlFile in Directory.GetFiles(basePath, "*.xml"))
                {
                    try { options.IncludeXmlComments(xmlFile); }
                    catch (InvalidOperationException) { }
                }

                // Last, so a consumer's callback sees the defaults above rather than a blank slate.
                // (Not every default is *replaceable* — SwaggerDoc, for one, is Add-only in Swashbuckle.)
                configure?.Invoke(options);
            });
        }

        public static void SpiderlyConfigureSwagger(this IApplicationBuilder app)
        {
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "API V1");
            });
        }
    }
}
