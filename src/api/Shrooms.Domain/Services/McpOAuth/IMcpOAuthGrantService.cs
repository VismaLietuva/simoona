using System.Threading.Tasks;

namespace Shrooms.Domain.Services.McpOAuth
{
    /// <summary>
    /// The token endpoint's database side: OAuth connections are PersonalAccessToken rows of kind OAuth, so the
    /// access token signs in like a personal access token (same checks, guard, audit log and revocation).
    /// Both methods must run against the tenant database the code or refresh token names.
    /// </summary>
    public interface IMcpOAuthGrantService
    {
        /// <summary>Redeems an authorization code. A second redemption revokes what the first one issued.</summary>
        Task<McpOAuthGrantResult> IssueAsync(McpOAuthAuthorization authorization);

        /// <summary>Swaps a refresh token for new access and refresh tokens; the old refresh token stops working.</summary>
        Task<McpOAuthGrantResult> RefreshAsync(string refreshToken, string clientId);
    }
}
