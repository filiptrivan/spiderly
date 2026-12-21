using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Localization;
using Microsoft.IdentityModel.Tokens;
using Spiderly.Security.Helpers;
using Spiderly.Shared;
using Spiderly.Shared.Contracts;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.ExternalAuth;
using System.Security.Cryptography;
using System.Text;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// The server-side external-login code flow (Option B2), up to a validated identity.
    /// <see cref="BeginAsync"/> builds the provider's authorize URL (PKCE + nonce + state) and a
    /// Data-Protection-signed state the caller keeps in a short-lived cookie. <see cref="CompleteAsync"/> checks
    /// that state, exchanges the code for an id token (with the client secret), and validates the token and its nonce.
    /// </summary>
    internal sealed class CodeFlowExternalLogin
    {
        private readonly ExternalAuthCodeFlow _codeFlow;
        private readonly IExternalAuthProviderRegistry _providers;
        private readonly IStringLocalizer _localizer;
        private readonly IDataProtector _protector;
        private readonly string _frontendUrl;

        public CodeFlowExternalLogin(
            ExternalAuthCodeFlow codeFlow,
            IExternalAuthProviderRegistry providers,
            IStringLocalizer localizer,
            IDataProtectionProvider dataProtectionProvider,
            string frontendUrl)
        {
            _codeFlow = codeFlow;
            _providers = providers;
            _localizer = localizer;
            _protector = dataProtectionProvider.CreateProtector("Spiderly.Security.ExternalLogin");
            _frontendUrl = frontendUrl;
        }

        /// <summary>
        /// The authorize URL and the signed state. <paramref name="redirectUri"/> is the backend callback,
        /// which must be registered with the provider.
        /// </summary>
        public async Task<(string AuthorizeUrl, string ProtectedState)> BeginAsync(string provider, string? returnUrl, string? browserId, string redirectUri)
        {
            ExternalProviderConfig config = _codeFlow.GetConfig(provider); // throws ExternalProviderNotConfigured if absent

            ExternalLoginState payload = new()
            {
                Provider = provider,
                // Sanitized before it is signed into the state, so the callback redirect can't be pointed off-site.
                ReturnUrl = SanitizeReturnUrl(returnUrl),
                State = UrlSafeToken.New(),
                Nonce = UrlSafeToken.New(),
                CodeVerifier = UrlSafeToken.New(64),
                BrowserId = browserId,
                RedirectUri = redirectUri,
            };

            string codeChallenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(payload.CodeVerifier)));

            string authorizeUrl = await _codeFlow.BuildAuthorizeUrlAsync(config, payload.State, payload.Nonce, codeChallenge, redirectUri);

            return (authorizeUrl, ExternalLoginProof.Protect(_protector, payload));
        }

        /// <summary>
        /// The validated identity of the login, with the browser id and the sanitized return URL that
        /// <see cref="BeginAsync"/> signed. Throws <see cref="SecurityViolationException"/> on a bad state or nonce.
        /// </summary>
        public async Task<(ExternalIdentity Identity, string? BrowserId, string ReturnUrl)> CompleteAsync(string? code, string? state, string protectedState)
        {
            ExternalLoginState? payload = ExternalLoginProof.Unprotect<ExternalLoginState>(_protector, protectedState);

            if (payload == null || string.IsNullOrWhiteSpace(state) || payload.State != state)
                throw new SecurityViolationException("External login state validation failed.");

            if (string.IsNullOrWhiteSpace(code))
                throw new BusinessException(_localizer["ExternalProviderNotConfiguredException"], ApiErrorCodes.ExternalProviderNotConfigured);

            ExternalProviderConfig config = _codeFlow.GetConfig(payload.Provider);

            string idToken = await _codeFlow.ExchangeCodeForIdTokenAsync(config, code, payload.CodeVerifier, payload.RedirectUri);

            ExternalIdentity externalIdentity = await _providers.Get(payload.Provider).ValidateAsync(idToken);

            ExternalLoginProof.VerifyNonce(idToken, payload.Nonce);

            return (externalIdentity, payload.BrowserId, payload.ReturnUrl);
        }

        /// <summary>
        /// Open-redirect guard: a return URL is honored only when its origin (scheme + host + port) exactly
        /// matches the configured frontend; anything else falls back to the frontend root. A prefix
        /// (<c>StartsWith</c>) check is avoided on purpose: a look-alike host such as
        /// <c>https://app.example.com.evil.com</c> starts with the allowed origin but is a different site.
        /// </summary>
        private string SanitizeReturnUrl(string? returnUrl)
        {
            if (!string.IsNullOrWhiteSpace(returnUrl) &&
                Uri.TryCreate(returnUrl, UriKind.Absolute, out Uri? target) &&
                Uri.TryCreate(_frontendUrl, UriKind.Absolute, out Uri? allowed) &&
                Uri.Compare(target, allowed, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return returnUrl;
            }

            return _frontendUrl;
        }

        // Only ever read back from a blob this class itself signed, so the non-null fields are always
        // present after a successful unprotect.
        private sealed class ExternalLoginState
        {
            public string Provider { get; set; } = null!;
            public string State { get; set; } = null!;
            public string Nonce { get; set; } = null!;
            public string CodeVerifier { get; set; } = null!;
            public string ReturnUrl { get; set; } = null!;
            public string? BrowserId { get; set; }
            public string RedirectUri { get; set; } = null!;
        }
    }
}
