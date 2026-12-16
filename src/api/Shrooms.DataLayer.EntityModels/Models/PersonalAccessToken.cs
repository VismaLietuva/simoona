using System;
using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models
{
    /// <summary>
    /// A bearer token for MCP clients: either a personal access token the user made (shown once), or an app
    /// connected through the MCP OAuth sign-in, whose access token rotates with a refresh token. Only SHA-256
    /// hashes of tokens are stored.
    /// </summary>
    public class PersonalAccessToken : BaseModelWithOrg
    {
        /// <summary>Lowercase hex SHA-256 of the whole token.</summary>
        public const int TokenHashLength = 64;

        public string UserId { get; set; }

        public virtual ApplicationUser User { get; set; }

        public string Name { get; set; }

        public string TokenHash { get; set; }

        public PersonalAccessTokenScope Scope { get; set; }

        public DateTime ExpiresAt { get; set; }

        public DateTime? LastUsedAt { get; set; }

        public DateTime? RevokedAt { get; set; }

        public PersonalAccessTokenKind Kind { get; set; }

        /// <summary>OAuth only: SHA-256 of the client_id, so a user has one connection per app.</summary>
        public string ClientKey { get; set; }

        /// <summary>OAuth only: SHA-256 of the current refresh token; replaced on every refresh.</summary>
        public string RefreshTokenHash { get; set; }

        /// <summary>OAuth only: SHA-256 of the refresh token this one replaced, so a stolen, already used one is noticed.</summary>
        public string PreviousRefreshTokenHash { get; set; }

        /// <summary>OAuth only: when the connection ends unless refreshed. ExpiresAt is the access token's expiry.</summary>
        public DateTime? RefreshExpiresAt { get; set; }

        /// <summary>OAuth only: SHA-256 of the authorization code's id, so a code works once.</summary>
        public string AuthorizationCodeId { get; set; }
    }
}
