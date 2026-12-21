using FluentValidation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Spiderly.Security.DTO;
using Spiderly.Security.Helpers;
using Spiderly.Security.Interfaces;
using Spiderly.Security.ValidationRules;
using Spiderly.Shared;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.ExternalAuth;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Notifications;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// The login flows (email code, external code flow, external id token) and the session refresh. Each
    /// flow ends in a session: tokens, or tokens as cookies. Override a virtual member to change one step.
    /// </summary>
    /// <typeparam name="TUser">The type of the user entity, which must implement the <see cref="IUser"/> interface.</typeparam>
    /// <typeparam name="TUserExternalLogin">The entity linking a user to an external provider login, implementing <see cref="IUserExternalLogin"/>.</typeparam>
    public class SecurityServiceBase<TUser, TUserExternalLogin>
        where TUser : class, IUser, new()
        where TUserExternalLogin : class, IUserExternalLogin, new()
    {
        private readonly IApplicationDbContext _context;
        private readonly IJwtAuthManager _jwtAuthManagerService;
        private readonly AuthenticationService _authenticationService;
        private readonly IStringLocalizer _localizer;
        private readonly AuthPolicyOptions _authPolicySettings;
        private readonly LoginVerificationEmailSender _loginVerificationEmailSender;
        private readonly CodeFlowExternalLogin _codeFlowLogin;
        private readonly IdTokenExternalLogin _idTokenLogin;
        private readonly ExternalUserResolver<TUser, TUserExternalLogin> _externalUserResolver;
        private readonly string _frontendUrl;

        public SecurityServiceBase(
            IApplicationDbContext context,
            IJwtAuthManager jwtAuthManagerService,
            IEmailingService emailingService,
            INotifier notifier,
            AuthenticationService authenticationService,
            IWebHostEnvironment environment,
            IStringLocalizer localizer,
            IOptions<AuthPolicyOptions> authPolicyOptions,
            IExternalAuthProviderRegistry externalAuthProviderRegistry,
            ExternalAuthCodeFlow externalAuthCodeFlow,
            IDataProtectionProvider dataProtectionProvider,
            IOptions<Spiderly.Shared.Settings> sharedSettings,
            TimeProvider timeProvider
        )
        {
            _context = context;
            _jwtAuthManagerService = jwtAuthManagerService;
            _authenticationService = authenticationService;
            _localizer = localizer;
            _authPolicySettings = authPolicyOptions.Value;
            _frontendUrl = sharedSettings.Value.FrontendUrl;
            _loginVerificationEmailSender = new LoginVerificationEmailSender(context, jwtAuthManagerService, emailingService, notifier, environment, localizer);
            _codeFlowLogin = new CodeFlowExternalLogin(externalAuthCodeFlow, externalAuthProviderRegistry, localizer, dataProtectionProvider, _frontendUrl);
            _idTokenLogin = new IdTokenExternalLogin(externalAuthProviderRegistry, localizer, dataProtectionProvider, timeProvider);
            _externalUserResolver = new ExternalUserResolver<TUser, TUserExternalLogin>(context, localizer, _authPolicySettings);
        }

        public virtual async Task<SendLoginVerificationEmailResultDTO> SendLoginVerificationEmail(LoginDTO loginDTO)
        {
            new LoginDTOValidationRules().ValidateAndThrow(loginDTO);

            // Canonicalized before anything reads it, so the account lookup below, the verification
            // code minted further down, and Login's validation of that code all key on ONE string
            // (see EmailNormalizer). Everything downstream reads loginDTO.Email rather than the
            // located row's own Email: a legacy row whose stored casing differs would otherwise
            // mint a code under a string Login's canonicalized request can never match.
            loginDTO.Email = EmailNormalizer.Normalize(loginDTO.Email);

            // Runs for its rejection of a disabled account as much as for its result.
            TUser? user = await Authenticate(loginDTO);

            if (user == null && _authPolicySettings.OnlyAdminCanAddUsers)
                throw new BusinessException(_localizer["AuthenticationEmailDoesNotExistException"]);

            return await _loginVerificationEmailSender.SendAsync(loginDTO.Email, loginDTO.BrowserId, CreateLoginEmailTemplate);
        }

        /// <summary>
        /// The subject and body of the login code mail, which <see cref="LoginVerificationEmailNotification"/> carries.
        /// Override it for the app's own login mail.
        /// </summary>
        /// <example>
        /// <code>
        /// public override EmailVerifyUIDTO CreateLoginEmailTemplate(string verificationCode) => new()
        /// {
        ///     Subject = $"Your login code: {verificationCode}",
        ///     Body = $"&lt;p&gt;Your code is &lt;b&gt;{verificationCode}&lt;/b&gt;.&lt;/p&gt;",
        /// };
        /// </code>
        /// </example>
        public virtual EmailVerifyUIDTO CreateLoginEmailTemplate(string verificationCode)
        {
            return new EmailVerifyUIDTO
            {
                Subject = _localizer["EmailAccountVerificationTitle"],
                Body = verificationCode
            };
        }

        public virtual async Task<AuthResultDTO> Login(VerificationTokenRequestDTO verificationRequestDTO)
        {
            new VerificationTokenRequestDTOValidationRules().ValidateAndThrow(verificationRequestDTO);

            // Same canonicalization SendLoginVerificationEmail applied, so the code minted there
            // validates here and the user this creates on a first login is stored canonically.
            verificationRequestDTO.Email = EmailNormalizer.Normalize(verificationRequestDTO.Email);

            // Can not be null, if its null it already has thrown
            LoginVerificationTokenDTO loginVerificationTokenDTO = await _jwtAuthManagerService.ValidateAndGetLoginVerificationTokenDTOAsync(
                verificationRequestDTO.VerificationCode, verificationRequestDTO.BrowserId, verificationRequestDTO.Email);

            return await _context.WithTransactionAsync(async () =>
            {
                // Check if the user already exists in the database
                TUser? user = await GetUserByEmailAsync(loginVerificationTokenDTO.Email);
                DbSet<TUser> userDbSet = _context.DbSet<TUser>();

                if (user == null)
                {
                    if (_authPolicySettings.OnlyAdminCanAddUsers)
                        throw new BusinessException(_localizer["AuthenticationEmailDoesNotExistException"]);

                    user = new TUser
                    {
                        Email = loginVerificationTokenDTO.Email,
                    };

                    await userDbSet.AddAsync(user);
                    await _context.SaveChangesAsync(); // Adding the new user which is logged in first time
                }
                else
                {
                    if (user.IsDisabled == true)
                        throw new BusinessException(_localizer["DisabledAccountException"]);
                }

                AuthResultDTO authResultDTO = await IssueTokensAsync(user, loginVerificationTokenDTO.BrowserId);

                await OnAfterLogin(authResultDTO);

                return authResultDTO;
            });
        }

        /// <summary>
        /// Step 1 of the server-side external-login flow (Option B2): the provider's authorize URL, and a signed
        /// state the caller stores in a short-lived cookie (see <see cref="CodeFlowExternalLogin"/>).
        /// </summary>
        public virtual Task<(string AuthorizeUrl, string ProtectedState)> BeginExternalLoginAsync(string provider, string? returnUrl, string? browserId, string redirectUri)
            => _codeFlowLogin.BeginAsync(provider, returnUrl, browserId, redirectUri);

        /// <summary>
        /// Step 2: validates the state, code and id token (see <see cref="CodeFlowExternalLogin"/>), resolves or
        /// links the user, issues the session as HttpOnly cookies, and returns the original returnUrl for the
        /// caller to redirect to.
        /// </summary>
        public virtual async Task<string> CompleteExternalLoginAsync(string? code, string? state, string protectedState)
        {
            (ExternalIdentity externalIdentity, string? browserId, string returnUrl) = await _codeFlowLogin.CompleteAsync(code, state, protectedState);

            await _context.WithTransactionAsync(async () =>
            {
                AuthResultDTO authResultDTO = await IssueTokensAsync(await ResolveExternalUser(externalIdentity), browserId);

                SetSessionCookies(authResultDTO);

                await OnAfterLogin(authResultDTO);
            });

            return returnUrl;
        }

        /// <summary>
        /// Builds the redirect used when the server-side external-login callback can't complete (e.g. the state
        /// cookie expired because the user lingered on the provider's account picker). Always targets the
        /// configured frontend origin — never an untrusted return URL — with an <c>externalAuthError</c> hint
        /// the SPA surfaces as a friendly message. <paramref name="code"/> is <c>expired</c> (took too long) or
        /// <c>failed</c> (invalid state/nonce, failed code exchange, or denied consent).
        /// </summary>
        public virtual string BuildExternalAuthErrorRedirectUrl(string code)
        {
            return $"{_frontendUrl.TrimEnd('/')}/?externalAuthError={Uri.EscapeDataString(code)}";
        }

        /// <summary>The one-time nonce of the id-token external login, which <see cref="LoginExternal"/> checks (see <see cref="IdTokenExternalLogin"/>).</summary>
        public virtual (string Nonce, string ProtectedNonce) CreateExternalLoginNonce() => _idTokenLogin.CreateNonce();

        /// <summary>The public config of each configured external login provider, for the SPA's sign-in buttons.</summary>
        public virtual List<ExternalProviderPublicDTO> GetExternalProviders() => _idTokenLogin.GetProviders();

        public virtual async Task<AuthResultDTO> LoginExternal(ExternalProviderDTO externalProviderDTO, string? protectedNonce)
        {
            ExternalIdentity externalIdentity = await _idTokenLogin.ValidateAsync(externalProviderDTO.Provider, externalProviderDTO.IdToken, protectedNonce);

            return await _context.WithTransactionAsync(async () =>
            {
                AuthResultDTO authResultDTO = await IssueTokensAsync(await ResolveExternalUser(externalIdentity), externalProviderDTO.BrowserId);

                await OnAfterLogin(authResultDTO);

                return authResultDTO;
            });
        }

        public virtual async Task OnAfterLogin(AuthResultDTO authResultDTO) { }

        public virtual async Task<AuthResultWithCookiesDTO> LoginWithCookies(VerificationTokenRequestDTO verificationRequestDTO)
        {
            AuthResultDTO authResultDTO = await Login(verificationRequestDTO);

            return SetSessionCookies(authResultDTO);
        }

        public virtual async Task<AuthResultWithCookiesDTO> LoginExternalWithCookies(ExternalProviderDTO externalProviderDTO, string? protectedNonce)
        {
            AuthResultDTO authResultDTO = await LoginExternal(externalProviderDTO, protectedNonce);

            return SetSessionCookies(authResultDTO);
        }

        public virtual async Task<AuthResultDTO> RefreshToken(RefreshTokenRequestDTO refreshTokenRequestDTO, string? accessToken)
        {
            if (string.IsNullOrWhiteSpace(refreshTokenRequestDTO.RefreshToken))
                throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]); // Not the real reason (e.g. the browser lost its cookies), but the clearest one for the user

            long? userIdFromAccessToken = null;

            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                List<Claim> claims = await _jwtAuthManagerService.GetClaimsForTheAccessTokenAsync(refreshTokenRequestDTO, accessToken);
                // Raw wire claim from JwtSecurityToken.Claims — the bearer middleware's inbound map (sub → NameIdentifier) has not been applied here.
                // !: self-issued tokens always carry sub (GenerateClaims), and the signature was just validated in GetClaimsForTheAccessTokenAsync.
                userIdFromAccessToken = long.Parse(claims.FirstOrDefault(x => x.Type == JwtRegisteredClaimNames.Sub)?.Value!);
            }

            // When access token cookie expired (browser deleted it), RefreshAsync derives user ID from refresh token storage.
            JwtAuthResultDTO jwtResult = await _jwtAuthManagerService.RefreshAsync(refreshTokenRequestDTO, userIdFromAccessToken);

            // RefreshAsync validates the token and derives the user id from it, but never reads the user
            // row — so without this check anything that invalidates a user between issuance and refresh
            // (row deleted, account disabled) stays invisible and the session survives until the refresh
            // token's own expiry. Login (Authenticate) and external login (ResolveExternalUser) both
            // reject a disabled user; refresh has to agree with them. Revoke rather than only reject:
            // a bare throw leaves the token valid and the client simply retries.
            TUser? user = await GetUserByIdAsync(jwtResult.UserId);

            if (user == null || user.IsDisabled == true)
            {
                await _jwtAuthManagerService.RemoveRefreshTokenByUserIdAsync(jwtResult.UserId);
                throw new SecurityTokenException(_localizer["ExpiredRefreshTokenException"]);
            }

            return new AuthResultDTO
            {
                UserId = jwtResult.UserId,
                Email = user.Email,
                AccessToken = jwtResult.AccessTokenDTO.TokenString,
                AccessTokenExpiresAt = jwtResult.AccessTokenDTO.ExpiresAt,
                RefreshToken = jwtResult.RefreshTokenDTO.TokenString
            };
        }

        public virtual async Task<AuthResultDTO> RefreshTokenWithHeaders(RefreshTokenRequestDTO refreshTokenRequestDTO)
        {
            string? accessToken = _authenticationService.GetAccessTokenFromHeader();
            return await RefreshToken(refreshTokenRequestDTO, accessToken);
        }

        public virtual async Task<AuthResultWithCookiesDTO> RefreshTokenWithCookies(string? browserId)
        {
            string? refreshToken = _authenticationService.GetRefreshTokenFromCookie();
            string? accessToken = _authenticationService.GetAccessTokenFromCookie();

            RefreshTokenRequestDTO refreshTokenRequestDTO = new RefreshTokenRequestDTO
            {
                RefreshToken = refreshToken,
                BrowserId = browserId
            };

            AuthResultDTO authResultDTO = await RefreshToken(refreshTokenRequestDTO, accessToken);

            return SetSessionCookies(authResultDTO);
        }

        /// <summary>
        /// The user row for <paramref name="id"/>, or <c>null</c> when it no longer exists. Used by the
        /// refresh path, which needs the whole row (email <b>and</b> disabled state) rather than a single column.
        /// </summary>
        public virtual async Task<TUser?> GetUserByIdAsync(long id)
        {
            return await _context.WithTransactionAsync(async () =>
            {
                return await _context.DbSet<TUser>().AsNoTracking().Where(x => x.Id == id).SingleOrDefaultAsync();
            });
        }

        public virtual async Task<TUser?> GetUserByEmailAsync(string email)
        {
            // Public and consumer-callable, so it canonicalizes its own argument rather than
            // trusting the caller (see EmailNormalizer).
            string normalized = EmailNormalizer.Normalize(email);

            return await _context.WithTransactionAsync(async () =>
            {
                return await _context.DbSet<TUser>().AsNoTracking().Where(x => x.Email == normalized).SingleOrDefaultAsync();
            });
        }

        /// <summary>
        /// The application user for a validated external identity, found, linked or created as
        /// <see cref="ExternalUserResolver{TUser, TUserExternalLogin}"/> describes. Runs inside the caller's transaction.
        /// </summary>
        protected virtual Task<TUser> ResolveExternalUser(ExternalIdentity externalIdentity) => _externalUserResolver.ResolveAsync(externalIdentity);

        /// <summary>
        /// The tokens of a signed-in <paramref name="user"/>. Every login path calls it, then <see cref="OnAfterLogin"/>,
        /// in one transaction, so an override (e.g. a first-login role bootstrap) runs on every path.
        /// </summary>
        private async Task<AuthResultDTO> IssueTokensAsync(TUser user, string? browserId)
        {
            JwtAuthResultDTO jwtAuthResultDTO = await _jwtAuthManagerService.GenerateAccessAndRefreshTokensAsync(user.Id, _authenticationService.GetIPAddress(), browserId);

            AuthResultDTO authResultDTO = new AuthResultDTO
            {
                UserId = user.Id,
                Email = user.Email,
                AccessToken = jwtAuthResultDTO.AccessTokenDTO.TokenString,
                AccessTokenExpiresAt = jwtAuthResultDTO.AccessTokenDTO.ExpiresAt,
                RefreshToken = jwtAuthResultDTO.RefreshTokenDTO.TokenString,
            };

            return authResultDTO;
        }

        /// <summary>Writes the session as cookies: the HttpOnly tokens and the auth result the SPA reads.</summary>
        private AuthResultWithCookiesDTO SetSessionCookies(AuthResultDTO authResultDTO)
        {
            AuthResultWithCookiesDTO authResultWithCookiesDTO = new AuthResultWithCookiesDTO
            {
                userId = authResultDTO.UserId,
                email = authResultDTO.Email,
                accessTokenExpiresAt = authResultDTO.AccessTokenExpiresAt,
            };

            _authenticationService.SetRefreshTokenCookie(authResultDTO.RefreshToken);
            _authenticationService.SetAccessTokenCookie(authResultDTO.AccessToken);
            _authenticationService.SetAuthResultCookie(authResultWithCookiesDTO);

            return authResultWithCookiesDTO;
        }

        private async Task<TUser?> Authenticate(LoginDTO loginDTO)
        {
            return await _context.WithTransactionAsync(async () =>
            {
                // Folds its own argument rather than trusting the caller to have done it two
                // statements earlier — the guarantee is then structural, not positional.
                string email = EmailNormalizer.Normalize(loginDTO.Email);

                TUser? currentUser = await _context.DbSet<TUser>()
                    .Where(x => x.Email == email)
                    .SingleOrDefaultAsync();

                if (currentUser == null)
                    return null;

                if (currentUser.IsDisabled == true)
                    throw new BusinessException(_localizer["DisabledAccountException"]);

                return currentUser;
            });
        }
    }
}
