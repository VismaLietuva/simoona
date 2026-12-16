using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using ModelContextProtocol.Server;
using Shrooms.Contracts.Constants;
using Simoona.Mcp;
using Simoona.Mcp.Access;

namespace Shrooms.Presentation.Api.McpHosting
{
    /// <summary>
    /// Every Simoona MCP tool, created once, and the choice of which of them one caller is offered. The same
    /// rules as the local server: write tools only with a read-write token, permission-bound tools only to
    /// holders of the permission, and an optional area filter (the endpoint's ?areas= query).
    /// </summary>
    public sealed class HostedMcpToolSet
    {
        private readonly IReadOnlyList<ToolEntry> _entries;
        private readonly IReadOnlyDictionary<string, McpServerTool> _tools;

        public HostedMcpToolSet()
        {
            _entries = ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly);
            _tools = ToolCatalog.Create(_entries).ToDictionary(tool => tool.ProtocolTool.Name, StringComparer.Ordinal);
        }

        public int Count => _entries.Count;

        /// <summary>
        /// Who the caller is, as the tools see it (the local server reads the same from Account/UserInfo).
        /// Null unless the caller signed in with a personal access token.
        /// </summary>
        public static SimoonaIdentity IdentityFor(ClaimsPrincipal user, IEnumerable<string> permissions)
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId) || user.FindFirstValue(PersonalAccessTokenConstants.ClaimTokenId) == null)
            {
                return null;
            }

            var canWrite = string.Equals(
                user.FindFirstValue(PersonalAccessTokenConstants.ClaimScope),
                nameof(Contracts.Enums.PersonalAccessTokenScope.ReadWrite),
                StringComparison.Ordinal);

            return new SimoonaIdentity(
                userId,
                user.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
                user.FindFirstValue(ClaimTypes.GivenName) ?? string.Empty,
                user.FindFirstValue(WebApiConstants.ClaimOrganizationName) ?? string.Empty,
                permissions,
                canWrite);
        }

        /// <summary>The tools this caller is offered; none without an identity.</summary>
        public McpServerPrimitiveCollection<McpServerTool> For(SimoonaIdentity identity, string areasQuery)
        {
            var collection = new McpServerPrimitiveCollection<McpServerTool>();
            foreach (var name in Names(identity, areasQuery))
            {
                collection.Add(_tools[name]);
            }

            return collection;
        }

        public IReadOnlyList<string> Names(SimoonaIdentity identity, string areasQuery)
        {
            return identity == null
                ? Array.Empty<string>()
                : ToolCatalog.AvailableTo(_entries, identity, ParseAreas(areasQuery)).Select(entry => entry.Name).ToList();
        }

        public IReadOnlyList<string> Names(ClaimsPrincipal user, IEnumerable<string> permissions, string areasQuery)
        {
            return Names(IdentityFor(user, permissions), areasQuery);
        }

        /// <summary>Every tool class, for checking that each can be created from the endpoint's services.</summary>
        public IEnumerable<Type> ToolTypes => _entries.Select(entry => entry.ToolType).Distinct();

        /// <summary>"posts,events" → [posts, events]; empty means every area.</summary>
        public static IReadOnlyCollection<string> ParseAreas(string areasQuery)
        {
            var areas = (areasQuery ?? string.Empty)
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(area => area.ToLowerInvariant())
                .Distinct()
                .ToList();

            return areas.Count > 0 ? areas : null;
        }
    }
}
