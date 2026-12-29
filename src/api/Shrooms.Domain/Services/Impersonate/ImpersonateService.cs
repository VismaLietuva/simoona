using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Domain.ServiceExceptions;
using Shrooms.Domain.Services.Jwt;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Shrooms.Domain.Services.Impersonate
{
    public class ImpersonateService : IImpersonateService
    {
        private readonly ShroomsUserManager _userManager;
        private readonly IJwtTokenService _jwtTokenService;

        public ImpersonateService(ShroomsUserManager userManager, IJwtTokenService jwtTokenService)
        {
            _userManager = userManager;
            _jwtTokenService = jwtTokenService;
        }

        public async Task<string> ImpersonateUserAsync(string userName, ClaimsPrincipal principal)
        {
            if (string.IsNullOrEmpty(userName))
            {
                throw new ServiceException("Target username must not be empty.");
            }

            if (principal?.Identity == null || !principal.Identity.IsAuthenticated || string.IsNullOrEmpty(principal.Identity.Name))
            {
                throw new ServiceException("Caller principal must be authenticated.");
            }

            var targetUser = await _userManager.FindByNameAsync(userName);
            if (targetUser == null)
            {
                throw new ServiceException($"User '{userName}' was not found.");
            }

            var extraClaims = new List<Claim>
            {
                new Claim(DataLayerConstants.ClaimUserImpersonation, true.ToString()),
                new Claim(DataLayerConstants.ClaimOriginalUsername, principal.Identity.Name),
                CallersSessionStamp(principal)
            };

            var originalUserId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(originalUserId))
            {
                extraClaims.Add(new Claim(DataLayerConstants.ClaimOriginalUserId, originalUserId));
            }

            return (await _jwtTokenService.GenerateTokenAsync(targetUser, extraClaims)).Token;
        }

        public async Task<string> RevertImpersonationAsync(ClaimsPrincipal principal)
        {
            if (principal == null || !principal.HasClaim(DataLayerConstants.ClaimUserImpersonation, true.ToString()))
            {
                throw new ServiceException("Revert is only valid during an active impersonation session.");
            }

            var originalUserId = principal.FindFirstValue(DataLayerConstants.ClaimOriginalUserId);
            var originalUserName = principal.FindFirstValue(DataLayerConstants.ClaimOriginalUsername);
            if (string.IsNullOrEmpty(originalUserId) && string.IsNullOrEmpty(originalUserName))
            {
                throw new ServiceException("Original username claim is missing from the impersonation token.");
            }

            // The id survives a username change after the token was issued; tokens from before the id claim carry only the name.
            var originalUser = string.IsNullOrEmpty(originalUserId)
                ? await _userManager.FindByNameAsync(originalUserName)
                : await _userManager.FindByIdAsync(originalUserId);

            if (originalUser == null)
            {
                throw new ServiceException($"User '{originalUserName}' was not found.");
            }

            return (await _jwtTokenService.GenerateTokenAsync(originalUser, new[] { CallersSessionStamp(principal) })).Token;
        }

        /// <summary>
        /// Neither call asks for a password, so the new token must not look like a new sign-in: a session from
        /// before a password reset would otherwise renew itself by impersonating someone and reverting.
        /// </summary>
        private static Claim CallersSessionStamp(ClaimsPrincipal principal)
        {
            return new Claim(WebApiConstants.ClaimSessionStamp, principal.FindFirstValue(WebApiConstants.ClaimSessionStamp) ?? string.Empty);
        }
    }
}
