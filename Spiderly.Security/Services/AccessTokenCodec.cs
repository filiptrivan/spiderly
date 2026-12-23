using Microsoft.Extensions.Localization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Spiderly.Security.DTO;
using Spiderly.Shared;
using System.Security.Claims;
using System.Text;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// Signs access tokens and reads them back. It holds the signing key, the issuer and the audience,
    /// and stores nothing.
    /// </summary>
    internal sealed class AccessTokenCodec
    {
        private static readonly JsonWebTokenHandler _jsonWebTokenHandler = new();

        private readonly JwtOptions _jwtSettings;
        private readonly AuthPolicyOptions _authPolicySettings;
        private readonly IStringLocalizer _localizer;
        private readonly TimeProvider _timeProvider;
        private readonly SigningCredentials _signingCredentials;
        private readonly TokenValidationParameters _validationParameters;

        public AccessTokenCodec(JwtOptions jwtSettings, AuthPolicyOptions authPolicySettings, IStringLocalizer localizer, TimeProvider timeProvider)
        {
            _jwtSettings = jwtSettings;
            _authPolicySettings = authPolicySettings;
            _localizer = localizer;
            _timeProvider = timeProvider;

            // Key/issuer/audience are fixed for the service lifetime, so build the signing credentials and
            // validation parameters once instead of per token issue/validate (both on the auth hot path).
            SymmetricSecurityKey signingKey = new(Encoding.UTF8.GetBytes(_jwtSettings.JwtKey));
            _signingCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
            _validationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = _jwtSettings.JwtIssuer,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = signingKey,
                ValidAudience = _jwtSettings.JwtAudience,
                ValidateAudience = true,
                ValidateLifetime = false, // Refresh deliberately reads claims from a possibly-expired access token
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }, // Pin HS256 to block alg-downgrade (e.g. "none")
                ClockSkew = TimeSpan.FromMinutes(_jwtSettings.ClockSkewMinutes),
            };
        }

        public AccessTokenDTO Issue(List<Claim> claims)
        {
            DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
            DateTime expiresAt = now.AddMinutes(_authPolicySettings.AccessTokenExpiration);

            SecurityTokenDescriptor tokenDescriptor = new SecurityTokenDescriptor
            {
                Issuer = _jwtSettings.JwtIssuer,
                Audience = _jwtSettings.JwtAudience,
                // All three from one clock: the handler would default iat/nbf to the machine's, which under any
                // other clock can put a token's start after its end.
                IssuedAt = now,
                NotBefore = now,
                Expires = expiresAt,
                Subject = new ClaimsIdentity(claims),
                SigningCredentials = _signingCredentials,
            };

            return new AccessTokenDTO
            {
                TokenString = _jsonWebTokenHandler.CreateToken(tokenDescriptor),
                ExpiresAt = expiresAt,
            };
        }

        /// <summary>
        /// Checks the signature, issuer and audience, but not the lifetime: the refresh flow reads the claims
        /// of an expired token. Throws a <see cref="SecurityTokenException"/> when the token is not valid.
        /// </summary>
        public async Task<JsonWebToken> ReadAsync(string accessToken)
        {
            if (string.IsNullOrWhiteSpace(accessToken))
                throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]); // It's not realy this reason, but it's easier then realy explaining the user what has happened, this could happen if he deleted the cache from the browser

            TokenValidationResult result = await _jsonWebTokenHandler.ValidateTokenAsync(accessToken, _validationParameters);

            if (result.IsValid == false) // ValidateTokenAsync reports failure via IsValid instead of throwing; the flow expects an exception
                throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]);

            if (result.SecurityToken is not JsonWebToken jwtToken)
                throw new InvalidOperationException("Expected a JsonWebToken from a successful validation result.");

            return jwtToken;
        }
    }
}
