using System.Linq;
using System.Security.Claims;
using System.Security.Principal;
using Shrooms.Contracts.Constants;

namespace Shrooms.Presentation.Common.Helpers
{
    public static class ClaimsHelper
    {
        public static string GetUserId(this IIdentity identity)
        {
            if (identity == null)
            {
                return null;
            }

            var claimsIdentity = identity as ClaimsIdentity;
            return claimsIdentity?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        }

        public static int GetOrganizationId(this IIdentity identity)
        {
            if (identity == null)
            {
                return 0;
            }

            var claimsIdentity = identity as ClaimsIdentity;
            var orgIdClaim = claimsIdentity?.FindFirst(WebApiConstants.ClaimOrganizationId);

            if (orgIdClaim == null)
            {
                return 0;
            }

            return int.Parse(orgIdClaim.Value);
        }

        public static string GetOrganizationName(this IIdentity identity)
        {
            if (identity == null)
            {
                return string.Empty;
            }

            var claimsIdentity = identity as ClaimsIdentity;
            var orgNameClaim = claimsIdentity?.FindFirst(WebApiConstants.ClaimOrganizationName);
            if (orgNameClaim == null)
            {
                return string.Empty;
            }

            return orgNameClaim.Value;
        }

        /// <summary>An administrator is acting as this user (ImpersonateService).</summary>
        public static bool IsImpersonated(this ClaimsPrincipal principal)
        {
            return principal.HasClaim(DataLayerConstants.ClaimUserImpersonation, true.ToString());
        }

        /// <summary>The user's security stamp, hashed, from when the session began (SessionStamp).</summary>
        public static string GetSessionStamp(this ClaimsPrincipal principal)
        {
            return principal.FindFirst(WebApiConstants.ClaimSessionStamp)?.Value;
        }

        /// <summary>The request signed in with a personal access token or a connected app, not a session.</summary>
        public static bool IsPersonalAccessToken(this ClaimsPrincipal principal)
        {
            return principal.HasClaim(claim => claim.Type == PersonalAccessTokenConstants.ClaimTokenId);
        }

        public static string GetOriginalUsername(this IPrincipal principal)
        {
            var claimsPrincipal = principal as ClaimsPrincipal;
            if (claimsPrincipal == null)
            {
                return string.Empty;
            }

            if (!claimsPrincipal.HasClaim(DataLayerConstants.ClaimUserImpersonation, true.ToString()))
            {
                return string.Empty;
            }

            var originalUsernameClaim = claimsPrincipal.Claims.SingleOrDefault(c => c.Type == DataLayerConstants.ClaimOriginalUsername);

            if (originalUsernameClaim == null)
            {
                return string.Empty;
            }

            return originalUsernameClaim.Value;
        }
    }
}
