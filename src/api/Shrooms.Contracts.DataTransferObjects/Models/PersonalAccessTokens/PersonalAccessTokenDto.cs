using System;
using Shrooms.Contracts.Enums;

namespace Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens
{
    /// <summary>A token as its owner sees it in the list; the secret is never returned again.</summary>
    public class PersonalAccessTokenDto
    {
        public int Id { get; set; }

        public string Name { get; set; }

        public PersonalAccessTokenScope Scope { get; set; }

        /// <summary>Personal (made in Settings) or OAuth (an app connected through the MCP sign-in).</summary>
        public PersonalAccessTokenKind Kind { get; set; }

        public DateTime Created { get; set; }

        public DateTime ExpiresAt { get; set; }

        public DateTime? LastUsedAt { get; set; }

        public DateTime? RevokedAt { get; set; }
    }
}
