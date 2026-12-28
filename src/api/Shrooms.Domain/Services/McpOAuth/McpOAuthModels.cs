using Shrooms.Contracts.Enums;

namespace Shrooms.Domain.Services.McpOAuth
{
    /// <summary>What a valid authorization code grants, decoded by the token endpoint.</summary>
    public class McpOAuthAuthorization
    {
        public string UserId { get; set; }

        public int OrganizationId { get; set; }

        public string TenantKey { get; set; }

        public string ClientId { get; set; }

        public string ClientName { get; set; }

        public PersonalAccessTokenScope Scope { get; set; }

        /// <summary>The code's random id; a code can be redeemed once.</summary>
        public string CodeId { get; set; }

        /// <summary>The stamp of the session that approved the app; a password reset since then voids the code.</summary>
        public string SessionStamp { get; set; }
    }

    public class McpOAuthTokens
    {
        public string AccessToken { get; set; }

        public string RefreshToken { get; set; }

        public int ExpiresInSeconds { get; set; }

        public PersonalAccessTokenScope Scope { get; set; }
    }

    /// <summary>Tokens, or an RFC 6749 error code with a description the client may show.</summary>
    public class McpOAuthGrantResult
    {
        public McpOAuthTokens Tokens { get; private set; }

        public string Error { get; private set; }

        public string ErrorDescription { get; private set; }

        public bool Succeeded => Tokens != null;

        /// <summary>The same request may succeed later, so the client should keep its tokens.</summary>
        public bool IsTemporary { get; private set; }

        public static McpOAuthGrantResult Success(McpOAuthTokens tokens)
        {
            return new McpOAuthGrantResult { Tokens = tokens };
        }

        public static McpOAuthGrantResult InvalidGrant(string description)
        {
            return new McpOAuthGrantResult { Error = "invalid_grant", ErrorDescription = description };
        }

        /// <summary>
        /// Not invalid_grant: MCP clients answer that by dropping their tokens and asking the user to sign in again.
        /// </summary>
        public static McpOAuthGrantResult TemporarilyUnavailable(string description)
        {
            return new McpOAuthGrantResult { Error = "temporarily_unavailable", ErrorDescription = description, IsTemporary = true };
        }
    }
}
