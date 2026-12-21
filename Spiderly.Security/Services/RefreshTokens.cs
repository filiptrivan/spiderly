using Microsoft.IdentityModel.Tokens;
using Spiderly.Security.DTO;
using Spiderly.Security.Interfaces;
using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// The refresh tokens of every session, read and removed by user, by (user, browser) pair or by expiry.
    /// A token's key in the storage is its token string.
    /// </summary>
    internal sealed class RefreshTokens
    {
        private readonly ITokenStorage<RefreshTokenDTO> _tokens;
        private readonly TimeProvider _timeProvider;

        public RefreshTokens(ITokenStorage<RefreshTokenDTO> tokens, TimeProvider timeProvider)
        {
            _tokens = tokens;
            _timeProvider = timeProvider;
        }

        public static string NewTokenString()
        {
            // 32 bytes: it would take approximately 1.84 x 10^60 years to guess the token using brute force at a rate of 1 billion guesses per second
            return Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32)); // Making it url safe
        }

        public async Task<IImmutableDictionary<string, RefreshTokenDTO>> GetAllAsync()
        {
            IEnumerable<KeyValuePair<string, RefreshTokenDTO>> tokens = await _tokens.GetAllAsync();
            return tokens.ToImmutableDictionary();
        }

        public Task<RefreshTokenDTO?> TryGetAsync(string tokenString) => _tokens.TryGetValueAsync(tokenString);

        public Task SaveAsync(RefreshTokenDTO token) => _tokens.AddOrUpdateAsync(token.TokenString, token);

        public Task RemoveAsync(string tokenString) => _tokens.TryRemoveAsync(tokenString);

        /// <summary>Every refresh token stored for this (user, browser) pair, superseded ones included.</summary>
        public async Task<List<RefreshTokenDTO>> ForBrowserAsync(long userId, string? browserId)
        {
            return (await ForUserAsync(userId))
                .Where(x => x.BrowserId == browserId)
                .ToList();
        }

        /// <summary>
        /// Removes every token of this (user, browser) pair, superseded ones included: logging out has to end
        /// the session, not just its newest hop, and a grace window routinely leaves a predecessor behind.
        /// Returns <c>false</c> when the pair has none.
        /// </summary>
        public async Task<bool> RemoveForBrowserAsync(long userId, string? browserId)
        {
            List<RefreshTokenDTO> browserTokens = await ForBrowserAsync(userId, browserId);

            foreach (RefreshTokenDTO browserToken in browserTokens)
                await _tokens.TryRemoveAsync(browserToken.TokenString);

            return browserTokens.Count > 0;
        }

        public async Task RemoveForUserAsync(long userId)
        {
            foreach (RefreshTokenDTO token in await ForUserAsync(userId))
                await _tokens.TryRemoveAsync(token.TokenString);
        }

        public async Task RemoveExpiredAsync()
        {
            DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
            IEnumerable<KeyValuePair<string, RefreshTokenDTO>> expiredTokens = await _tokens.WhereAsync(x => x.Value.ExpiresAt < now);
            foreach (var expiredToken in expiredTokens)
                await _tokens.TryRemoveAsync(expiredToken.Key);
        }

        /// <summary>
        /// <c>true</c> when the user's newest token (by expiry) was issued to another IP address than
        /// <paramref name="ipAddress"/>, or the user has no token.
        /// </summary>
        public async Task<bool> IsNewestIpAddressOtherThanAsync(long userId, string? ipAddress)
        {
            return (await ForUserAsync(userId)).OrderByDescending(x => x.ExpiresAt).FirstOrDefault()?.IpAddress != ipAddress;
        }

        /// <summary>
        /// Keeps the user's live tokens of at most <paramref name="allowedBrowsers"/> browsers, and removes
        /// the ones that expire first.
        /// </summary>
        public async Task TrimToBrowserCapAsync(long userId, int allowedBrowsers)
        {
            // Superseded tokens are the retired half of a browser's session, not extra browsers, and exactly
            // one live token survives per browser — so counting live ones counts browsers, which is what the
            // cap is named after. Counting every record would let a burst of refreshes evict a live session.
            List<RefreshTokenDTO> liveTokens = (await ForUserAsync(userId)).Where(x => x.IsSuperseded == false).ToList();
            if (liveTokens.Count <= allowedBrowsers)
                return;

            foreach (RefreshTokenDTO excessToken in liveTokens.OrderBy(x => x.ExpiresAt).Take(liveTokens.Count - allowedBrowsers))
                await _tokens.TryRemoveAsync(excessToken.TokenString);
        }

        private async Task<IEnumerable<RefreshTokenDTO>> ForUserAsync(long userId)
        {
            return (await _tokens.GetByIndexAsync(RefreshTokenDTO.UserIdIndex, userId.ToString())).Select(x => x.Value);
        }
    }
}
