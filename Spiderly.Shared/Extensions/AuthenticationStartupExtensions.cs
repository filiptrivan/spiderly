using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.ExternalAuth;
using Spiderly.Shared.Security;
using System.Text;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers JWT bearer authentication, the permission policies and CSRF guard that come with it, and the
    /// external-login services; and adds the CSRF middleware the guard asks for.
    /// </summary>
    public static class AuthenticationStartupExtensions
    {
        /// <summary>
        /// The services <c>spiderly.AddAuthentication()</c> brings: bearer authentication, authorization, the
        /// permission-policy provider, the boot guards for its handler and the CSRF middleware, and external login.
        /// </summary>
        internal static void SpiderlyAddAuthenticationModule(this IServiceCollection services)
        {
            services.SpiderlyAddAuthentication();
            services.AddAuthorization();

            // Permission-as-policy: this dynamic provider materializes a `perm:<Code>` policy on demand, so an
            // endpoint can declare [Authorize(SpiderlyAuthorizationPolicies.ForPermission(code))] without
            // pre-registering each policy. Falls through to the default provider for every other policy name.
            // The matching PermissionAuthorizationHandler (which delegates to the consumer's AuthorizationService
            // so its override/API-key cap applies) is wired alongside the security services via
            // AddSpiderlyAuthorization<TAuthorizationService>() — it lives in Spiderly.Security, which this
            // assembly cannot reference, so it cannot be registered here.
            services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();

            // Fail loud at boot if the consumer enabled [AuthGuard(...)] (the provider above) but never registered
            // the satisfying handler (forgot AddSpiderlyAuthorization). Without this guard the requirement has no
            // handler, can never Succeed(), and every permission-gated endpoint silently 403s. The guard inspects
            // the final service collection at startup (after the consumer's post-AddSpiderly registrations run).
            services.AddSingleton<IStartupFilter>(new PermissionHandlerRegistrationGuard(services));

            // CSRF protection is global and opt-out (UseSpiderlyCsrf + [IgnoreCsrf]), not an endpoint
            // attribute — per ASP.NET's own antiforgery guidance, per-endpoint opt-in leaves endpoints
            // unprotected by mistake. It used to ride inside [AuthGuard], which had exactly that shape.
            // The guard fails boot if the consumer never adds the middleware.
            services.AddSingleton<IStartupFilter, CsrfRegistrationGuard>();

            // Resolves a provider code to its id-token validator. Built eagerly at first resolution from
            // the configured providers (+ any consumer-registered custom IExternalAuthProvider), so the
            // generic OIDC validator works config-only. Singleton: holds the per-provider discovery/JWKS caches.
            services.AddSingleton<IExternalAuthProviderRegistry, ExternalAuthProviderRegistry>();

            // Server-side OAuth code-flow helper (Option B2): discovery + authorize-URL + code→token exchange.
            // Singleton: caches a ConfigurationManager per authority.
            services.AddSingleton<ExternalAuthCodeFlow>();
        }

        public static void SpiderlyAddAuthentication(this IServiceCollection services)
        {
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer();

            // Configure the bearer options from the validated JwtOptions / TokenKeyOptions, so the signing
            // key comes from the same Options instance ValidateOnStart guards — a missing JwtKey surfaces the
            // friendly OptionsValidationException instead of a raw ArgumentNullException from GetBytes(null).
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<JwtOptions>, IOptions<TokenKeyOptions>, TimeProvider>((options, jwtOptions, tokenKeyOptions, timeProvider) =>
            {
                JwtOptions jwt = jwtOptions.Value;
                TokenKeyOptions tokenKeys = tokenKeyOptions.Value;

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        PathString path = context.HttpContext.Request.Path;

                        string accessTokenKey = tokenKeys.AccessTokenKey;

                        // SignalR clients can't set HTTP headers, so hubs accept the token via query string
                        if (path.StartsWithSegments("/api/hubs"))
                        {
                            string? accessToken = context.Request.Query[accessTokenKey];

                            if (!string.IsNullOrEmpty(accessToken))
                            {
                                context.Token = accessToken;
                                return Task.CompletedTask;
                            }
                        }

                        // SSR frameworks (e.g. Next.js) can't set Authorization headers on server-side requests, so fall back to cookie
                        if (string.IsNullOrEmpty(context.Token))
                        {
                            if (context.Request.Cookies.TryGetValue(accessTokenKey, out string? cookieToken) &&
                                !string.IsNullOrWhiteSpace(cookieToken))
                            {
                                context.Token = cookieToken;
                                return Task.CompletedTask;
                            }
                        }

                        return Task.CompletedTask;
                    }
                };

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true, // GetTokenAsync() returns null for rejected tokens, so code that needs the raw token uses Helper.GetAccessTokenFromHeader/Cookie() instead
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.JwtIssuer,
                    ValidAudience = jwt.JwtAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.JwtKey)),
                    ClockSkew = TimeSpan.FromMinutes(jwt.ClockSkewMinutes),
                    // The app's clock, the one JwtAuthManagerService issues tokens by. Without it IdentityModel
                    // judges lifetime by the machine's clock: its own TimeProvider is internal (8.19.2), and the
                    // bearer handler passes it nothing, even with a TimeProvider registered.
                    LifetimeValidator = LifetimeJudgedBy(timeProvider),
                };
            });
        }

        // IdentityModel's own lifetime check (ValidatorUtilities.ValidateLifetime, 8.19.2, unchanged from 8.7.0) with only the clock swapped,
        // exception types included, so a rejected token fails exactly as before: the bearer handler reports an
        // expired token through SecurityTokenExpiredException.Expires.
        private static LifetimeValidator LifetimeJudgedBy(TimeProvider timeProvider) =>
            (notBefore, expires, securityToken, parameters) =>
            {
                // A LifetimeValidator replaces the ValidateLifetime switch as well as the check.
                if (!parameters.ValidateLifetime)
                    return true;

                if (!expires.HasValue && parameters.RequireExpirationTime)
                    throw new SecurityTokenNoExpirationException("The token has no expiration time.");

                if (notBefore.HasValue && expires.HasValue && notBefore.Value > expires.Value)
                    throw new SecurityTokenInvalidLifetimeException($"The token's NotBefore '{notBefore.Value:o}' is after its Expires '{expires.Value:o}'.")
                    {
                        NotBefore = notBefore,
                        Expires = expires,
                    };

                DateTime now = timeProvider.GetUtcNow().UtcDateTime;

                if (notBefore.HasValue && notBefore.Value > now + parameters.ClockSkew)
                    throw new SecurityTokenNotYetValidException($"The token is not valid before '{notBefore.Value:o}'; now is '{now:o}'.")
                    {
                        NotBefore = notBefore.Value,
                    };

                if (expires.HasValue && expires.Value < now - parameters.ClockSkew)
                    throw new SecurityTokenExpiredException($"The token expired at '{expires.Value:o}'; now is '{now:o}'.")
                    {
                        Expires = expires.Value,
                    };

                return true;
            };

        /// <summary>
        /// Adds <see cref="SpiderlyCsrfMiddleware"/>: state-changing requests authenticated by cookie must carry
        /// the <c>X-CSRF</c> header. Place it <b>after</b> <c>UseRouting()</c> (it reads endpoint metadata for the
        /// <c>[IgnoreCsrf]</c> opt-out) and before <c>UseAuthorization()</c>.
        /// </summary>
        /// <remarks>
        /// Required whenever Spiderly authentication is enabled — <c>CsrfRegistrationGuard</c> fails the boot if
        /// this is missing. See <see cref="SpiderlyCsrfMiddleware"/> for how the defense works and why it depends
        /// on the app's CORS origin allow-list.
        /// </remarks>
        /// <param name="app">The application builder.</param>
        public static void UseSpiderlyCsrf(this IApplicationBuilder app)
        {
            // Stamped on THIS builder, so a branch-only registration leaves the root unmarked and the guard
            // fails — see CsrfRegistrationGuard for why that is the correct answer.
            app.Properties[CsrfRegistrationGuard.RegisteredKey] = true;
            app.UseMiddleware<SpiderlyCsrfMiddleware>();
        }
    }
}
