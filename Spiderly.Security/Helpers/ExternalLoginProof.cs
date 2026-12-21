using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.JsonWebTokens;
using Spiderly.Shared.Exceptions;
using System.Security.Claims;
using System.Text.Json;

namespace Spiderly.Security.Helpers
{
    /// <summary>
    /// The two proofs both external-login flows check: a payload the server signed with Data Protection
    /// (the code flow's state, the id-token flow's nonce), and the nonce an id token echoes.
    /// </summary>
    internal static class ExternalLoginProof
    {
        public static string Protect<T>(IDataProtector protector, T payload) => protector.Protect(JsonSerializer.Serialize(payload));

        /// <summary>
        /// The payload <see cref="Protect"/> signed, or <c>null</c> when it is missing, tampered, expired or
        /// signed with another key.
        /// </summary>
        public static T? Unprotect<T>(IDataProtector protector, string? protectedPayload) where T : class
        {
            if (string.IsNullOrWhiteSpace(protectedPayload))
                return null;

            try
            {
                return JsonSerializer.Deserialize<T>(protector.Unprotect(protectedPayload));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Throws <see cref="SecurityViolationException"/> unless the <c>nonce</c> claim of <paramref name="idToken"/>
        /// is <paramref name="expectedNonce"/>. This binds the token to the login that asked for it (token
        /// injection, replay and login-CSRF guard).
        /// </summary>
        public static void VerifyNonce(string idToken, string expectedNonce)
        {
            string? tokenNonce = new JsonWebTokenHandler().ReadJsonWebToken(idToken).TryGetClaim("nonce", out Claim nonceClaim) ? nonceClaim.Value : null;

            if (string.IsNullOrWhiteSpace(tokenNonce) || tokenNonce != expectedNonce)
                throw new SecurityViolationException("External login nonce mismatch.");
        }
    }
}
