namespace Shrooms.Contracts.Constants
{
    public static class PersonalAccessTokenConstants
    {
        public const string AuthenticationScheme = "PersonalAccessToken";

        /// <summary>Every token starts with this, followed by the tenant key, an underscore and the secret.</summary>
        public const string TokenPrefix = "smn_pat_";

        /// <summary>Random bytes in the secret; written as lowercase hex.</summary>
        public const int SecretByteLength = 32;

        public const int MaxNameLength = 100;

        public const int MaxActiveTokensPerUser = 10;

        public const int MinLifetimeInDays = 1;

        public const int MaxLifetimeInDays = 90;

        public const int DefaultLifetimeInDays = 30;

        public const string ClaimTokenId = "PersonalAccessTokenId";

        public const string ClaimScope = "PersonalAccessTokenScope";

        /// <summary>OAuth refresh tokens: this prefix, the tenant key, an underscore and the secret.</summary>
        public const string RefreshTokenPrefix = "smn_ort_";

        /// <summary>How long an OAuth access token works before the client must refresh it.</summary>
        public const int OAuthAccessTokenMinutes = 60;

        /// <summary>An OAuth connection ends when it goes unused (unrefreshed) this long.</summary>
        public const int OAuthRefreshTokenDays = 30;

        /// <summary>An app connection ends this long after the user approved it, however often it refreshes.</summary>
        public const int OAuthMaxConnectionDays = 365;

        /// <summary>A refresh token presented again within this time of being replaced is a client retry, not theft.</summary>
        public const int OAuthRefreshReuseGraceSeconds = 60;

        public const string OAuthScopeRead = "mcp:read";

        public const string OAuthScopeWrite = "mcp:write";
    }
}
