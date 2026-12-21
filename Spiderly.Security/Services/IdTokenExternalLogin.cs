using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Localization;
using Microsoft.IdentityModel.JsonWebTokens;
using Spiderly.Shared.Contracts;
using Spiderly.Security.DTO;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.ExternalAuth;
using System.Security.Claims;
using System.Text.Json;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// The client-side (GIS / id-token) external login, up to a validated identity. <see cref="CreateNonce"/>
    /// gives a one-time nonce: the raw nonce, which the SPA passes to the provider so it is echoed into the id
    /// token's <c>nonce</c> claim, and a Data-Protection-signed copy the caller keeps in a short-lived HttpOnly
    /// cookie. <see cref="ValidateAsync"/> checks the echoed claim against that cookie. This binds the login to
    /// the browser and makes the id token single-use (replay and login-CSRF guard).
    /// </summary>
    internal sealed class IdTokenExternalLogin
    {
        private const int NonceLifetimeMinutes = 15;

        private readonly IExternalAuthProviderRegistry _providers;
        private readonly IStringLocalizer _localizer;
        private readonly IDataProtector _nonceProtector;
        private readonly TimeProvider _timeProvider;

        public IdTokenExternalLogin(
            IExternalAuthProviderRegistry providers,
            IStringLocalizer localizer,
            IDataProtectionProvider dataProtectionProvider,
            TimeProvider timeProvider)
        {
            _providers = providers;
            _localizer = localizer;
            _nonceProtector = dataProtectionProvider.CreateProtector("Spiderly.Security.ExternalLoginNonce");
            _timeProvider = timeProvider;
        }

        public List<ExternalProviderPublicDTO> GetProviders()
        {
            return _providers.GetPublicConfigs()
                .Select(x => new ExternalProviderPublicDTO
                {
                    Code = x.Code,
                    Authority = x.Authority,
                    ClientId = x.ClientId,
                    Label = x.Label,
                })
                .ToList();
        }

        public (string Nonce, string ProtectedNonce) CreateNonce()
        {
            string nonce = CodeFlowExternalLogin.GenerateUrlToken();

            ExternalLoginNonce payload = new()
            {
                Nonce = nonce,
                ExpiresAt = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(NonceLifetimeMinutes),
            };

            return (nonce, _nonceProtector.Protect(JsonSerializer.Serialize(payload)));
        }

        /// <summary>
        /// The identity of a provider's <paramref name="idToken"/>, once the token is valid and echoes the nonce of
        /// <paramref name="protectedNonce"/>. Throws <see cref="SecurityViolationException"/> when the nonce is
        /// missing, tampered or expired, or does not match the token's <c>nonce</c> claim.
        /// </summary>
        public async Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? protectedNonce)
        {
            // Localized guard here; the registry's own throw is an internal safety net.
            if (_providers.IsConfigured(provider) == false)
                throw new BusinessException(_localizer["ExternalProviderNotConfiguredException"], ApiErrorCodes.ExternalProviderNotConfigured);

            ExternalIdentity externalIdentity = await _providers.Get(provider).ValidateAsync(idToken);

            VerifyNonce(idToken, protectedNonce);

            return externalIdentity;
        }

        /// <summary>The <c>nonce</c> claim of <paramref name="idToken"/>, read without validation, or <c>null</c>.</summary>
        internal static string? ReadNonceClaim(string idToken)
        {
            return new JsonWebTokenHandler().ReadJsonWebToken(idToken).TryGetClaim("nonce", out Claim nonceClaim) ? nonceClaim.Value : null;
        }

        private void VerifyNonce(string idToken, string? protectedNonce)
        {
            ExternalLoginNonce? payload = null;

            if (string.IsNullOrWhiteSpace(protectedNonce) == false)
            {
                try
                {
                    payload = JsonSerializer.Deserialize<ExternalLoginNonce>(_nonceProtector.Unprotect(protectedNonce));
                }
                catch
                {
                    payload = null; // tampered / expired / wrong key → treated as no nonce
                }
            }

            if (payload == null || payload.ExpiresAt < _timeProvider.GetUtcNow().UtcDateTime)
                throw new SecurityViolationException("External login nonce is missing or expired.");

            string? tokenNonce = ReadNonceClaim(idToken);

            if (string.IsNullOrWhiteSpace(tokenNonce) || tokenNonce != payload.Nonce)
                throw new SecurityViolationException("External login nonce mismatch.");
        }

        // Only ever round-tripped through the Data-Protection payload this class itself writes.
        private sealed class ExternalLoginNonce
        {
            public string Nonce { get; set; } = null!;
            public DateTime ExpiresAt { get; set; }
        }
    }
}
