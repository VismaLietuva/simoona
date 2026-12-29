namespace Shrooms.Contracts.DataTransferObjects.Models.McpAccess
{
    /// <summary>Whether the signed-in user may create personal access tokens for the MCP server.</summary>
    public class McpAccessStatusDto
    {
        public bool HasAccess { get; set; }
    }
}
