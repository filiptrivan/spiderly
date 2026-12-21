using Microsoft.Extensions.Localization;
using Spiderly.Security.DTO;
using Spiderly.Security.Interfaces;
using Spiderly.Shared.Exceptions;
using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// Issues the six-digit codes of the email login, checks a code the user types, and applies the
    /// per-address resend policy. Each code lives in the login verification token storage until it expires.
    /// </summary>
    internal sealed class LoginVerificationCodes
    {
        private readonly ITokenStorage<LoginVerificationTokenDTO> _tokens;
        private readonly IStringLocalizer _localizer;
        private readonly AuthPolicyOptions _authPolicySettings;
        private readonly TimeProvider _timeProvider;

        public LoginVerificationCodes(ITokenStorage<LoginVerificationTokenDTO> tokens, IStringLocalizer localizer, AuthPolicyOptions authPolicySettings, TimeProvider timeProvider)
        {
            _tokens = tokens;
            _localizer = localizer;
            _authPolicySettings = authPolicySettings;
            _timeProvider = timeProvider;
        }

        private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

        public async Task<IImmutableDictionary<string, LoginVerificationTokenDTO>> GetAllAsync()
        {
            IEnumerable<KeyValuePair<string, LoginVerificationTokenDTO>> tokens = await _tokens.GetAllAsync();
            return tokens.ToImmutableDictionary();
        }

        public async Task<LoginVerificationTokenDTO> ValidateAndGetAsync(string verificationTokenKey, string? browserId, string email)
        {
            await RemoveExpiredAsync();

            // Doing this because there is a chance of generating two same codes.
            LoginVerificationTokenDTO? loginVerificationTokenDTO = await _tokens.TryGetValueAsync(verificationTokenKey);
            if (loginVerificationTokenDTO != null && (loginVerificationTokenDTO.Email != email || loginVerificationTokenDTO.BrowserId != browserId))
                loginVerificationTokenDTO = null;

            if (loginVerificationTokenDTO == null)
                throw new ExpiredVerificationException(_localizer["ExpiredVerificationCodeException"]); // We can not allow user to "send again" from here, because it is deleted

            IEnumerable<KeyValuePair<string, LoginVerificationTokenDTO>> emailTokens = await _tokens.GetByIndexAsync(LoginVerificationTokenDTO.EmailIndex, loginVerificationTokenDTO.Email);
            KeyValuePair<string, LoginVerificationTokenDTO> lastVerificationToken = emailTokens
                .OrderByDescending(x => x.Value.ExpiresAt)
                .FirstOrDefault();

            if (verificationTokenKey != lastVerificationToken.Key)
                throw new ExpiredVerificationException(_localizer["LatestVerificationCodeException"]);

            return loginVerificationTokenDTO;
        }

        public async Task<string> GenerateAndSaveAsync(string userEmail, string? browserId)
        {
            DateTime now = UtcNow();
            LoginVerificationTokenDTO loginVerificationTokenDTO = new LoginVerificationTokenDTO
            {
                Email = userEmail,
                BrowserId = browserId,
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(_authPolicySettings.VerificationTokenExpiration),
            };

            string code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            await _tokens.AddOrUpdateAsync(code, loginVerificationTokenDTO);
            return code;
        }

        /// <summary>
        /// Returns <c>true</c> when a new login-verification email to <paramref name="email"/> should be
        /// suppressed by the per-address resend policy — either because the most recent code was issued
        /// within <see cref="AuthPolicyOptions.VerificationCodeResendCooldownSeconds"/>, or because the
        /// number of currently-valid codes has reached
        /// <see cref="AuthPolicyOptions.MaxActiveVerificationCodesPerEmail"/>. Both limits are per-address
        /// and IP-independent, so they hold against a distributed sender that the caller-key rate limiter
        /// cannot stop. Expired codes are ignored. Callers should silently report success when this returns
        /// <c>true</c> (the caller already holds a fresh code), so the endpoint leaks neither whether an
        /// address exists nor that it is being targeted.
        /// </summary>
        public async Task<bool> IsSendBlockedAsync(string email)
        {
            DateTime now = UtcNow();

            List<LoginVerificationTokenDTO> activeTokens =
                (await _tokens.GetByIndexAsync(LoginVerificationTokenDTO.EmailIndex, email))
                .Select(x => x.Value)
                .Where(x => x.ExpiresAt > now)
                .ToList();

            if (activeTokens.Count == 0)
                return false;

            int cooldownSeconds = _authPolicySettings.VerificationCodeResendCooldownSeconds;
            if (cooldownSeconds > 0 && activeTokens.Max(x => x.CreatedAt) > now.AddSeconds(-cooldownSeconds))
                return true;

            int maxActive = _authPolicySettings.MaxActiveVerificationCodesPerEmail;
            if (maxActive > 0 && activeTokens.Count >= maxActive)
                return true;

            return false;
        }

        private async Task RemoveExpiredAsync()
        {
            DateTime now = UtcNow();
            IEnumerable<KeyValuePair<string, LoginVerificationTokenDTO>> expiredTokens = await _tokens.WhereAsync(x => x.Value.ExpiresAt < now);
            foreach (var expiredToken in expiredTokens)
            {
                await _tokens.TryRemoveAsync(expiredToken.Key);
            }
        }
    }
}
