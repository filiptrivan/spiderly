using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Services;
using System.Text.Json;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The HTTP answer that <see cref="SpiderlyExceptionHandler"/> gives an exception thrown by a generated action,
/// with the passthrough localizer, so each message is its key.
/// </summary>
internal static class ExceptionAnswer
{
    internal static async Task<(int StatusCode, JsonDocument Body)> HandleAsync(Exception exception)
    {
        SpiderlyExceptionHandler handler = new(
            NullLogger<SpiderlyExceptionHandler>.Instance,
            new PassthroughStringLocalizer(),
            new ProductionEnvironment(),
            Options.Create(new TokenKeyOptions()),
            new CookieManager(Options.Create(new CookieSettings())),
            new SpiderlyPrincipalAccessor(new HttpContextAccessor()));

        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        Assert.True(await handler.TryHandleAsync(context, exception, CancellationToken.None));

        context.Response.Body.Position = 0;
        using StreamReader reader = new(context.Response.Body);
        return (context.Response.StatusCode, JsonDocument.Parse(await reader.ReadToEndAsync()));
    }

    internal static string[] FieldErrorKeys(JsonDocument body) =>
        body.RootElement.GetProperty("fieldErrors").EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();

    private sealed class ProductionEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Spiderly.SourceGenerators.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
