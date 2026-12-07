using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using System.Security.Cryptography;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// The JWT access token: reads it from a request's Authorization header or cookie, and generates the secret key that signs it.
    /// </summary>
    public static class AccessTokens
    {
        /// <summary>
        /// Reads the access token from the Authorization: Bearer header, or <c>null</c> when the request carries none.
        /// </summary>
        public static string? GetAccessTokenFromHeader(HttpContext context)
        {
            string? authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                string token = authHeader.Substring("Bearer ".Length).Trim();
                if (!string.IsNullOrEmpty(token))
                    return token;
            }

            return null;
        }

        /// <summary>
        /// Whether the request carries a bearer token, without materializing it. A presence check on a global
        /// path must not copy the token: <see cref="GetAccessTokenFromHeader"/> allocates a fresh string holding
        /// the whole JWT (600-1200 chars) only for the caller to compare it to null.
        /// </summary>
        public static bool HasBearerToken(HttpContext context)
        {
            StringValues authHeader = context.Request.Headers.Authorization;
            if (authHeader.Count == 0)
                return false;

            string? value = authHeader[0];

            return value != null
                && value.AsSpan().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                && value.AsSpan("Bearer ".Length).IsWhiteSpace() == false;
        }

        /// <summary>
        /// Reads the access token from the cookie, or <c>null</c> when the cookie is absent or blank.
        /// </summary>
        public static string? GetAccessTokenFromCookie(HttpContext context, string accessTokenKey)
        {
            if (context.Request.Cookies.TryGetValue(accessTokenKey, out string? cookieToken) &&
                !string.IsNullOrWhiteSpace(cookieToken))
            {
                return cookieToken;
            }

            return null;
        }

        /// <summary>
        /// Generates a cryptographically secure JWT secret key as a Base64 string. <br/><br/>
        /// The strength depends on the byte size (default 64 bytes = 512 bits ~ 88 characters).
        /// </summary>
        /// <param name="byteSize">Number of random bytes (default: 64)</param>
        /// <returns>Base64-encoded secret key</returns>
        public static string GenerateJwtSecretKey(int byteSize = 64)
        {
            if (byteSize < 1)
                throw new ArgumentException("Byte size must be at least 1.", nameof(byteSize));

            byte[] randomBytes = new byte[byteSize];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(randomBytes);
            }
            return Convert.ToBase64String(randomBytes);
        }
    }
}
