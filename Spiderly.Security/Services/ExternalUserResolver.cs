using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Spiderly.Security.Helpers;
using Spiderly.Security.Interfaces;
using Spiderly.Shared.Contracts;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.ExternalAuth;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// Finds, links or creates the application user for a validated external identity. It links by the
    /// provider's stable subject first (rename-proof). For a first-time login it links to an existing user
    /// with the same provider-verified email, or creates one, as <see cref="AuthPolicyOptions.AutoLinkByVerifiedEmail"/>
    /// and <see cref="AuthPolicyOptions.OnlyAdminCanAddUsers"/> allow. An unverified email is always rejected.
    /// Runs inside the caller's transaction.
    /// </summary>
    internal sealed class ExternalUserResolver<TUser, TUserExternalLogin>
        where TUser : class, IUser, new()
        where TUserExternalLogin : class, IUserExternalLogin, new()
    {
        private readonly IApplicationDbContext _context;
        private readonly IStringLocalizer _localizer;
        private readonly AuthPolicyOptions _authPolicySettings;

        public ExternalUserResolver(IApplicationDbContext context, IStringLocalizer localizer, AuthPolicyOptions authPolicySettings)
        {
            _context = context;
            _localizer = localizer;
            _authPolicySettings = authPolicySettings;
        }

        public async Task<TUser> ResolveAsync(ExternalIdentity externalIdentity)
        {
            DbSet<TUser> userDbSet = _context.DbSet<TUser>();
            DbSet<TUserExternalLogin> loginDbSet = _context.DbSet<TUserExternalLogin>();

            // 1. Already linked by (provider, subject) — the stable, rename-proof key.
            long? linkedUserId = await loginDbSet
                .Where(x => x.Provider == externalIdentity.Provider && x.ProviderKey == externalIdentity.Subject)
                .Select(x => (long?)x.UserId)
                .SingleOrDefaultAsync();

            if (linkedUserId != null)
            {
                TUser? linkedUser = await userDbSet.Where(x => x.Id == linkedUserId.Value).SingleOrDefaultAsync();

                if (linkedUser == null)
                    throw new BusinessException(_localizer["AuthenticationEmailDoesNotExistException"]);

                if (linkedUser.IsDisabled == true)
                    throw new BusinessException(_localizer["DisabledAccountException"]);

                return linkedUser;
            }

            // 2. Not linked yet — auto-provisioning keys the account on the email, so the provider must
            // return one. Some providers (e.g. Facebook) can complete a login with no email (the user
            // declined the email permission, or a phone-only account).
            if (string.IsNullOrWhiteSpace(externalIdentity.Email))
                throw new BusinessException(_localizer["ExternalEmailMissingException"], ApiErrorCodes.ExternalEmailMissing);

            // 3. An email is present — it must be provider-verified (or the provider trusted via
            // TrustEmailVerified) before we link or create an account from it.
            if (externalIdentity.EmailVerified != true)
                throw new BusinessException(_localizer["ExternalEmailNotVerifiedException"], ApiErrorCodes.EmailNotVerified);

            // The provider asserts whatever casing it holds, and it need not match what we stored on
            // an earlier sign-in — Google returning "Kupac@Example.com" for an account created as
            // "kupac@example.com" must LINK to it, not auto-provision a second one.
            string externalEmail = EmailNormalizer.Normalize(externalIdentity.Email);

            TUser? user = await userDbSet.Where(x => x.Email == externalEmail).SingleOrDefaultAsync();

            if (user != null)
            {
                if (user.IsDisabled == true)
                    throw new BusinessException(_localizer["DisabledAccountException"]);

                if (_authPolicySettings.AutoLinkByVerifiedEmail == false)
                    throw new BusinessException(_localizer["ExternalLinkingRequiresSignInException"]);
            }
            else
            {
                if (_authPolicySettings.OnlyAdminCanAddUsers)
                    throw new BusinessException(_localizer["AuthenticationEmailDoesNotExistException"]);

                user = new TUser { Email = externalEmail };
                await userDbSet.AddAsync(user);
                await _context.SaveChangesAsync(); // Persist so the new user has an Id to link against.
            }

            TUserExternalLogin externalLogin = new()
            {
                UserId = user.Id,
                Provider = externalIdentity.Provider,
                ProviderKey = externalIdentity.Subject,
            };
            await loginDbSet.AddAsync(externalLogin);
            await _context.SaveChangesAsync();

            return user;
        }
    }
}
