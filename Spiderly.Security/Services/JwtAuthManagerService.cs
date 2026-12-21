using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Spiderly.Security.DTO;
using Spiderly.Security.Helpers;
using Spiderly.Security.Interfaces;
using Spiderly.Shared;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;
using Microsoft.IdentityModel.JsonWebTokens;
using System.Collections.Immutable;
using System.Security.Claims;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// Runs the session flows of JWT authentication: it issues an access and refresh token pair, rotates it
    /// on refresh and ends it on logout. It signs tokens with <see cref="AccessTokenCodec"/>, keeps refresh
    /// tokens in <see cref="RefreshTokens"/> and hands the email login codes to <see cref="LoginVerificationCodes"/>.
    /// </summary>
    public class JwtAuthManagerService : IJwtAuthManager, IDisposable
    {
        private readonly RefreshTokens _refreshTokens;
        private readonly IStringLocalizer _localizer;
        private readonly AuthPolicyOptions _authPolicySettings;
        private readonly TimeProvider _timeProvider;
        private readonly AccessTokenCodec _accessTokenCodec;
        private readonly LoginVerificationCodes _loginVerificationCodes;

        public JwtAuthManagerService(
            ITokenStorage<RefreshTokenDTO> refreshTokenStorage,
            ITokenStorage<LoginVerificationTokenDTO> loginVerificationTokenStorage,
            IStringLocalizer localizer,
            IOptions<JwtOptions> jwtOptions,
            IOptions<AuthPolicyOptions> authPolicyOptions,
            TimeProvider timeProvider)
        {
            _refreshTokens = new RefreshTokens(refreshTokenStorage, timeProvider);
            _localizer = localizer;
            _authPolicySettings = authPolicyOptions.Value;
            _timeProvider = timeProvider;
            _accessTokenCodec = new AccessTokenCodec(jwtOptions.Value, _authPolicySettings, localizer, timeProvider);
            _loginVerificationCodes = new LoginVerificationCodes(loginVerificationTokenStorage, localizer, _authPolicySettings, timeProvider);
        }

        public virtual Task<IImmutableDictionary<string, RefreshTokenDTO>> GetUsersRefreshTokensReadOnlyDictionaryAsync()
            => _refreshTokens.GetAllAsync();

        public virtual Task<IImmutableDictionary<string, LoginVerificationTokenDTO>> GetUsersLoginVerificationTokensReadOnlyDictionaryAsync()
            => _loginVerificationCodes.GetAllAsync();

        #region Refresh

        /// <summary>
        /// 1. Stole refresh but doesn't have access - we validate if he has access
        /// 2. Stole a refresh from one user, he has his own valid access - we log both of them out because they have different emails
        /// 3. Stole access but no refresh
        /// 4. Stole both - we can't do anything to him, we only try to stop him if he's on a different ip address
        /// </summary>
        /// <param name="userIdFromAccessToken">
        /// User ID extracted from the (possibly expired) access token. Null when the access token cookie
        /// has expired and been deleted by the browser — in that case the user ID is derived from the
        /// refresh token storage instead.
        /// </param>
        /// <param name="request">The refresh token request containing the refresh token string and browser ID.</param>
        public virtual async Task<JwtAuthResultDTO> RefreshAsync(RefreshTokenRequestDTO request, long? userIdFromAccessToken)
        {
            await RemoveExpiredRefreshTokensAsync();

            // A token this service has never issued, or one already past the end of its grace window, lands
            // here as null. Both are genuinely dead sessions and belong on the login page.
            // !: callers reject a missing refresh token before calling (SecurityServiceBase.RefreshToken's IsNullOrWhiteSpace guard)
            RefreshTokenDTO? existingRefreshToken = await _refreshTokens.TryGetAsync(request.RefreshToken!);
            if (existingRefreshToken == null)
            {
                throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]);
            }

            long userId = userIdFromAccessToken ?? existingRefreshToken.UserId;

            // Unauthenticating both user, this could happen if someone stoled access token (aleksa.trivan), and has own valid refresh token (filip.trivan), he could indefinedly generate access tokens for the (aleksa.trivan) then
            // This is not solving this problem (hacker can not change claims in the jwt token): https://stackoverflow.com/questions/27301557/if-you-can-decode-jwt-how-are-they-secure we are doing that with Decoding JWT token.
            // It is not posible for the user to change the email of the refresh token, even if it is, if the user change the email in the refresh token, it doesn't matter, we will find based on the refresh token code not email
            if (userIdFromAccessToken.HasValue && existingRefreshToken.UserId != userIdFromAccessToken.Value) // Could happen if someone gives me access and refresh for different users, i don't know which of these he stole so i unauthenticate both
            {
                await RemoveRefreshTokenByUserIdAsync(existingRefreshToken.UserId);
                await RemoveRefreshTokenByUserIdAsync(userIdFromAccessToken.Value);
                throw new SecurityViolationException("The user id can't be different in refresh and access token.");
            }
            if (_authPolicySettings.AllowTheUseOfAppWithDifferentIpAddresses == false && await _refreshTokens.IsNewestIpAddressOtherThanAsync(existingRefreshToken.UserId, existingRefreshToken.IpAddress))
            {
                // Future idea: track the user's frequently-used devices as a "device family", flag a suspicious
                // one by some heuristic, and require multi-factor auth on it — if the client opted into MFA at all.
                await RemoveRefreshTokenByUserIdAsync(existingRefreshToken.UserId); // Don't need to delete for userDTO also, because we already did that
                throw new SecurityTokenException(_localizer["TwoDifferentIpAddressesRefreshException"]);
            }

            // Presenting a superseded token means this request was composed before the rotation's cookie came
            // back — routine with a second tab, or with another app under the same cookie domain. Answer with
            // the token that replaced it instead of rotating again: a second rotation would leave the client
            // that won the race holding a token that is itself superseded, and the two would keep chasing
            // each other. No new token is issued here, so the browser cap below cannot have been exceeded.
            if (existingRefreshToken.IsSuperseded)
            {
                // Retiring always leaves exactly one live token per (user, browser), so "the token that
                // replaced this one" is that live token — however many rotations the caller slept through.
                RefreshTokenDTO? successorRefreshToken = (await _refreshTokens.ForBrowserAsync(existingRefreshToken.UserId, existingRefreshToken.BrowserId))
                    .FirstOrDefault(x => x.IsSuperseded == false);

                // No live token left means the session itself is gone (logged out or revoked), which is the
                // same dead end as an unknown token.
                if (successorRefreshToken == null)
                    throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]);

                return new JwtAuthResultDTO
                {
                    UserId = userId,
                    AccessTokenDTO = _accessTokenCodec.Issue(GenerateClaims(userId)), // the caller refreshed because its own was expiring
                    RefreshTokenDTO = successorRefreshToken,
                };
            }

            // We can assume that userEmailFromAccessToken and refreshTokenEmail are the same, because if they are not anyway we will go through and delete everything
            await _refreshTokens.TrimToBrowserCapAsync(userId, _authPolicySettings.AllowedBrowsersForTheSingleUser);

            return await GenerateAccessAndRefreshTokensAsync(userId, existingRefreshToken.IpAddress, request.BrowserId); // need to recover the original claims
        }

        protected readonly SemaphoreSlim _generateAccessAndRefreshTokensLock = new(1, 1);

        /// <summary>
        /// Password and verificationExpiration (minutes) are only needed if we are registering the account, for email verification
        /// </summary>
        public virtual async Task<JwtAuthResultDTO> GenerateAccessAndRefreshTokensAsync(long userId, string? ipAddress, string? browserId)
        {
            List<Claim> claims = GenerateClaims(userId);

            AccessTokenDTO accessTokenDTO = _accessTokenCodec.Issue(claims);

            RefreshTokenDTO refreshTokenDTO = new RefreshTokenDTO
            {
                UserId = userId,
                IpAddress = ipAddress,
                BrowserId = browserId,
                TokenString = UrlSafeToken.New(),
                ExpiresAt = UtcNow().AddMinutes(_authPolicySettings.RefreshTokenExpiration),
            };

            await _generateAccessAndRefreshTokensLock.WaitAsync();
            try
            {
                await SupersedeLastRefreshTokenFromTheSameBrowserAndUserIdAsync(browserId, userId); // userId also because the hacker could manipulate browserId, but he can't userId

                // It will always generate new token,
                // it is beneficial if the user open the application from different devices
                // if the user open the application on the multiple tabs in the same browser, we are working with the local storage so it will not make the difference
                await _refreshTokens.SaveAsync(refreshTokenDTO);
            }
            finally
            {
                _generateAccessAndRefreshTokensLock.Release();
            }

            return new JwtAuthResultDTO
            {
                UserId = userId,
                AccessTokenDTO = accessTokenDTO,
                RefreshTokenDTO = refreshTokenDTO,
            };
        }

        /// <summary>
        /// Emits the JWT user id as the RFC 7519 <c>"sub"</c> claim. Request-time readers see it as
        /// <see cref="ClaimTypes.NameIdentifier"/> after the bearer middleware's default inbound map;
        /// code reading raw <see cref="JsonWebToken"/> claims (e.g. the refresh flow) must look up
        /// <see cref="JwtRegisteredClaimNames.Sub"/> instead, because no middleware mapping applies there.
        /// Also stamps the <see cref="PrincipalClaims.PrincipalKind"/> claim: the email-login flow only ever
        /// issues tokens for the built-in human principal, so the kind is always <see cref="PrincipalKinds.User"/>.
        /// This is what lets authorization dispatch to the right principal kind once an app has more than one.
        /// </summary>
        public virtual List<Claim> GenerateClaims(long userId)
        {
            return new List<Claim>
            {
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(PrincipalClaims.PrincipalKind, PrincipalKinds.User),
            };
        }

        private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

        public virtual async Task<List<Claim>> GetClaimsForTheAccessTokenAsync(RefreshTokenRequestDTO request, string accessToken)
        {
            List<Claim> principalClaims;

            try
            {
                JsonWebToken jwtToken = await _accessTokenCodec.ReadAsync(accessToken); // We are not validating the jwt token here, we are just reading claims so we don't need to go to the database
                principalClaims = jwtToken.Claims.ToList();
            }
            catch (Exception)
            {
                // !: reached only from the refresh flow, which already rejected a missing refresh token
                await _refreshTokens.RemoveAsync(request.RefreshToken!); // If the user hadn't access token but trying somehow to do something ilegal, remove the passed refresh also
                throw;
            }

            return principalClaims; // It's not possible to return null, if there is no exception it will return, if there is the catch block will throw
        }

        /// <summary>
        /// If the malicious user is deleting browser id, and sending request with refresh token like that we will delete every refresh token for that user
        /// </summary>
        public virtual async Task LogoutAsync(string? browserId, long userId)
        {
            bool foundTheUser = await RemoveLastRefreshTokenFromTheSameBrowserAndUserIdAsync(browserId, userId);

            if (foundTheUser == false)
            {
                await RemoveRefreshTokenByUserIdAsync(userId);
            }
        }

        /// <summary>
        /// Retires the live refresh token of this (user, browser) in favour of the one being issued. With a
        /// grace window configured the old token is kept, marked superseded and expiring at the end of the
        /// window, so a request that was already in flight with it is answered rather than rejected; at zero
        /// it is deleted outright. Either way exactly one live token per pair survives, which is what lets a
        /// superseded token be resolved by lookup instead of by a stored pointer.
        /// Override to hook token retirement (audit, device records); see
        /// <see cref="AuthPolicyOptions.RefreshTokenGraceSeconds"/>.
        /// </summary>
        protected virtual async Task SupersedeLastRefreshTokenFromTheSameBrowserAndUserIdAsync(string? browserId, long userId)
        {
            // Normally exactly one — the semaphore around the caller keeps rotation atomic — but iterate
            // anyway: this used to be a SingleOrDefault, which turned any second token into a 500 on every
            // later login, and a second backend instance has no shared lock to prevent one.
            List<RefreshTokenDTO> liveBrowserTokens = (await _refreshTokens.ForBrowserAsync(userId, browserId))
                .Where(x => x.IsSuperseded == false)
                .ToList();

            int graceSeconds = _authPolicySettings.RefreshTokenGraceSeconds;

            foreach (RefreshTokenDTO liveBrowserToken in liveBrowserTokens)
            {
                if (graceSeconds <= 0)
                {
                    await _refreshTokens.RemoveAsync(liveBrowserToken.TokenString);
                    continue;
                }

                liveBrowserToken.IsSuperseded = true;
                // Shortening ExpiresAt is what ends the grace window: the storage TTL follows it, so the
                // token cleans itself up and needs no separate sweep. Keep the window well under
                // AccessTokenExpiration, or superseded records outnumber live ones.
                liveBrowserToken.ExpiresAt = UtcNow().AddSeconds(graceSeconds);
                await _refreshTokens.SaveAsync(liveBrowserToken);
            }
        }

        /// <summary>
        /// If we found the user => true
        /// If we didn't find the user => false
        /// </summary>
        public virtual Task<bool> RemoveLastRefreshTokenFromTheSameBrowserAndUserIdAsync(string? browserId, long userId)
            => _refreshTokens.RemoveForBrowserAsync(userId, browserId);

        public virtual Task RemoveExpiredRefreshTokensAsync() => _refreshTokens.RemoveExpiredAsync();

        public virtual Task RemoveRefreshTokenByUserIdAsync(long userId) => _refreshTokens.RemoveForUserAsync(userId);

        #endregion

        #region Login verification

        public virtual Task<LoginVerificationTokenDTO> ValidateAndGetLoginVerificationTokenDTOAsync(string verificationTokenKey, string? browserId, string email)
            => _loginVerificationCodes.ValidateAndGetAsync(verificationTokenKey, browserId, email);

        public virtual Task<string> GenerateAndSaveLoginVerificationCodeAsync(string userEmail, string? browserId)
            => _loginVerificationCodes.GenerateAndSaveAsync(userEmail, browserId);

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
        /// <example>
        /// <code>
        /// if (await _jwtAuthManagerService.IsLoginVerificationSendBlockedAsync(userEmail))
        ///     return new SendLoginVerificationEmailResultDTO { Message = string.Empty };
        /// </code>
        /// </example>
        public virtual Task<bool> IsLoginVerificationSendBlockedAsync(string email)
            => _loginVerificationCodes.IsSendBlockedAsync(email);

        #endregion

        public void Dispose()
        {
            _generateAccessAndRefreshTokensLock?.Dispose();
        }
    }
}
