using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Spiderly.Security.DTO;
using Spiderly.Security.Interfaces;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Notifications;

namespace Spiderly.Security.Services
{
    /// <summary>
    /// Makes a login verification code for an address and delivers it by one of three ways: the login mail on the outbox,
    /// the code in the response (development with no emailing), or nothing when the address is throttled.
    /// </summary>
    internal sealed class LoginVerificationEmailSender
    {
        private readonly IApplicationDbContext _context;
        private readonly IJwtAuthManager _jwtAuthManagerService;
        private readonly IEmailingService _emailingService;
        private readonly INotifier _notifier;
        private readonly IWebHostEnvironment _environment;
        private readonly IStringLocalizer _localizer;

        public LoginVerificationEmailSender(
            IApplicationDbContext context,
            IJwtAuthManager jwtAuthManagerService,
            IEmailingService emailingService,
            INotifier notifier,
            IWebHostEnvironment environment,
            IStringLocalizer localizer)
        {
            _context = context;
            _jwtAuthManagerService = jwtAuthManagerService;
            _emailingService = emailingService;
            _notifier = notifier;
            _environment = environment;
            _localizer = localizer;
        }

        /// <summary>
        /// <paramref name="email"/> is the canonical address (see <c>EmailNormalizer</c>), which keys the code.
        /// <paramref name="createEmailTemplate"/> gives the subject and body of the login mail for a code.
        /// </summary>
        public async Task<SendLoginVerificationEmailResultDTO> SendAsync(string email, string? browserId, Func<string, EmailVerifyUIDTO> createEmailTemplate)
        {
            // Per-recipient guard against inbox-flooding / email-quota abuse on this (storefront-and-admin
            // shared) endpoint — see IsLoginVerificationSendBlockedAsync. Only applied when emailing is
            // configured, i.e. a real email would actually be sent; the dev inline-code path sends none, so
            // local/e2e logins are unaffected. Silently report success — never an error — so the endpoint
            // leaks neither whether the address exists nor that it's being targeted.
            if (_emailingService.IsConfigured()
                && await _jwtAuthManagerService.IsLoginVerificationSendBlockedAsync(email))
            {
                return new SendLoginVerificationEmailResultDTO { Message = string.Empty };
            }

            string verificationCode = await _jwtAuthManagerService.GenerateAndSaveLoginVerificationCodeAsync(email, browserId);

            if (_environment.IsDevelopment() && !_emailingService.IsConfigured())
            {
                return new SendLoginVerificationEmailResultDTO
                {
                    Message = _localizer["VerificationCodeDevelopmentMode", verificationCode],
                    VerificationCode = verificationCode
                };
            }

            // Why the outbox: LoginVerificationEmailNotification.
            EmailVerifyUIDTO emailTemplate = createEmailTemplate(verificationCode);
            await _context.WithTransactionAsync(async () =>
            {
                _notifier.Notify(new LoginVerificationEmailNotification
                {
                    EmailAddress = email,
                    Subject = emailTemplate.Subject,
                    Body = emailTemplate.Body,
                });
                await _context.SaveChangesAsync();
            });

            return new SendLoginVerificationEmailResultDTO
            {
                Message = string.Empty
            };
        }
    }
}
