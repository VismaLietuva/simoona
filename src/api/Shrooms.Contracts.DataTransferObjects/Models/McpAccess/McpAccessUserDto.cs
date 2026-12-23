using System;

namespace Shrooms.Contracts.DataTransferObjects.Models.McpAccess
{
    /// <summary>A user allowed to use the MCP server, as the Organization tab lists them.</summary>
    public class McpAccessUserDto
    {
        public string UserId { get; set; }

        public string FullName { get; set; }

        public string Email { get; set; }

        public string PictureId { get; set; }

        public DateTime GrantedAt { get; set; }

        /// <summary>Tokens that are neither revoked nor expired.</summary>
        public int ActiveTokens { get; set; }

        /// <summary>Most recent use of any of the user's tokens, or null when none was used yet.</summary>
        public DateTime? LastUsedAt { get; set; }
    }
}
