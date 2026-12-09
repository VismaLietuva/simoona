using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Shrooms.Contracts.Constants;

namespace Shrooms.Presentation.Api.McpHosting.OAuth
{
    /// <summary>
    /// Answers unauthenticated /mcp requests with the RFC 9728 challenge, so an OAuth-capable MCP client finds
    /// the protected resource metadata, then the authorization server, and starts the sign-in. Runs before
    /// MultiTenancyMiddleware, which would otherwise answer a bare 401 (no token means no tenant).
    /// </summary>
    public class McpOAuthChallengeMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly McpOAuthUrls _urls;

        public McpOAuthChallengeMiddleware(RequestDelegate next, McpOAuthUrls urls)
        {
            _next = next;
            _urls = urls;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (!context.Request.Path.StartsWithSegments(HostedMcpExtensions.Path) || context.User.Identity?.IsAuthenticated == true)
            {
                await _next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = Challenge(
                _urls,
                tokenWasSent: !string.IsNullOrEmpty(context.Request.Headers.Authorization),
                viaPathBase: context.Request.PathBase.HasValue);
        }

        /// <summary>Points at the metadata of the address the client used (with or without /api), so its resource check passes.</summary>
        public static string Challenge(McpOAuthUrls urls, bool tokenWasSent, bool viaPathBase = true)
        {
            var scope = $"{PersonalAccessTokenConstants.OAuthScopeRead} {PersonalAccessTokenConstants.OAuthScopeWrite}";
            var error = tokenWasSent ? ", error=\"invalid_token\"" : string.Empty;
            return $"Bearer resource_metadata=\"{urls.ProtectedResourceMetadataFor(viaPathBase)}\", scope=\"{scope}\"{error}";
        }
    }
}
