namespace Shrooms.DataLayer.EntityModels.Models
{
    /// <summary>
    /// A user an organization administrator allowed to use the MCP server (AI assistants). Only these
    /// users can create personal access tokens, and their tokens sign in only while the row exists.
    /// </summary>
    public class McpAccessUser : BaseModelWithOrg
    {
        public string UserId { get; set; }

        public virtual ApplicationUser User { get; set; }
    }
}
