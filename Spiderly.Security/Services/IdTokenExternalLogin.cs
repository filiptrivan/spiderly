using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Localization;
using Spiderly.Security.DTO;
using Spiderly.Security.Helpers;
using Spiderly.Shared.Contracts;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.ExternalAuth;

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

        /// <summary>The public config of each configured provider, for the SPA's sign-in buttons.</summary>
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
            string nonce = UrlSafeToken.New();

            ExternalLoginNonce payload = new()
            {
                Nonce = nonce,
                ExpiresAt = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(NonceLifetimeMinutes),
            };

            return (nonce, ExternalLoginProof.Protect(_nonceProtector, payload));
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

            ExternalLoginNonce? payload = ExternalLoginProof.Unprotect<ExternalLoginNonce>(_nonceProtector, protectedNonce);

            if (payload == null || payload.ExpiresAt < _timeProvider.GetUtcNow().UtcDateTime)
                throw new SecurityViolationException("External login nonce is missing or expired.");

            ExternalLoginProof.VerifyNonce(idToken, payload.Nonce);

            return externalIdentity;
        }

        // Only ever round-tripped through the Data-Protection payload this class itself writes.
        private sealed class ExternalLoginNonce
        {
            public string Nonce { get; set; } = null!;
            public DateTime ExpiresAt { get; set; }
        }
    }
}
