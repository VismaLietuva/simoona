using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Api.Filters;
using Shrooms.Presentation.Api.McpHosting.OAuth;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Shrooms.Contracts.Constants;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Helpers;
using Simoona.Mcp;
using Simoona.Mcp.Access;

namespace Shrooms.Presentation.Api.McpHosting
{
    /// <summary>
    /// The hosted MCP endpoint (/api/mcp): the same tools as the local simoona-mcp server, served over
    /// Streamable HTTP so people only paste a URL and their personal access token into their MCP client.
    /// Each tool call goes back through the REST API with the caller's own token, so every permission check,
    /// the read-only rule and the audit log apply exactly as for any other token request.
    /// </summary>
    public static class HostedMcpExtensions
    {
        public const string Path = "/mcp";
        public const string PolicyName = "HostedMcp";

        private const string SelfClientName = "SimoonaHostedMcpSelf";

        /// <summary>HttpContext.Items key of the caller's SimoonaIdentity, set when the request's tools are chosen.</summary>
        public static readonly object IdentityKey = new object();

        /// <summary>
        /// Registers the endpoint's services. The tools call the API at the configured ApiUrl, never at an
        /// address taken from the request, so a forged Host header cannot point them anywhere else.
        /// </summary>
        public static IServiceCollection AddHostedMcp(this IServiceCollection services, IConfiguration configuration)
        {
            if (!TryGetSelfBaseUrl(configuration["ApiUrl"], out var apiBaseUrl))
            {
                return services;
            }

            services.AddHttpContextAccessor();
            services.AddSingleton<HostedMcpToolSet>();
            services.AddHttpClient(SelfClientName, client =>
            {
                client.BaseAddress = apiBaseUrl;
                client.Timeout = TimeSpan.FromSeconds(30);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("simoona-hosted-mcp");
            });
            services.AddScoped(CreateApiClient);

            // Several tools take the caller's identity (permissions, user id), as they do in the local server.
            services.AddScoped(provider => provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.Items[IdentityKey] as SimoonaIdentity
                ?? throw new InvalidOperationException("The MCP caller's identity is only known while an /mcp request is served."));

            services.AddAuthorization(options => options.AddPolicy(PolicyName, policy => policy
                .AddAuthenticationSchemes(PersonalAccessTokenConstants.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(PersonalAccessTokenConstants.ClaimTokenId)));

            AddOAuth(services, configuration);

            services
                .AddMcpServer(options =>
                {
                    options.ServerInfo = new Implementation { Name = "simoona", Title = "Simoona", Version = typeof(SimoonaApiClient).Assembly.GetName().Version?.ToString() ?? "1.0.0" };
                    options.ServerInstructions = ServerInstructions.Text;
                })
                .WithHttpTransport(options =>
                {
                    // No sessions: any API instance can serve any request, and the tools are chosen per request.
                    options.SessionMode = HttpServerSessionMode.Stateless;
                    options.ConfigureSessionOptions = OfferCallersToolsAsync;
                });

            return services;
        }

        /// <summary>Answers unauthenticated /mcp requests with the OAuth challenge. Call after authentication, before tenancy.</summary>
        public static void UseHostedMcpChallenge(this WebApplication app)
        {
            if (app.Services.GetService<McpOAuthUrls>() != null)
            {
                app.UseMiddleware<McpOAuthChallengeMiddleware>();
            }
        }

        public static void MapHostedMcp(this WebApplication app)
        {
            if (app.Services.GetService<HostedMcpToolSet>() == null)
            {
                app.Logger.LogWarning("The hosted MCP endpoint is off: ApiUrl is not an absolute http(s) address, so its tools would have no API to call.");
                return;
            }

            app.MapMcp(Path)
                .RequireAuthorization(PolicyName)
                .WithMetadata(new PersonalAccessTokenAnyMethodAttribute())
                .ExcludeFromDescription();

            var urls = app.Services.GetService<McpOAuthUrls>();
            if (urls == null)
            {
                app.Logger.LogWarning("The MCP OAuth sign-in is off: ApiUrl or ClientUrl is not an absolute http(s) address.");
                return;
            }

            // RFC 9728 and RFC 8414 discovery documents, at the well-known paths with and without the path suffix.
            app.MapGet("/.well-known/oauth-protected-resource", () => Results.Json(ProtectedResourceMetadata(urls)))
                .AllowAnonymous().ExcludeFromDescription();
            app.MapGet("/.well-known/oauth-protected-resource/{**rest}", (string rest) => Results.Json(ProtectedResourceMetadata(urls, urls.IsMetadataPathViaPathBase(rest))))
                .AllowAnonymous().ExcludeFromDescription();

            foreach (var path in new[] { "/.well-known/oauth-authorization-server", "/.well-known/oauth-authorization-server/{**rest}" })
            {
                app.MapGet(path, () => Results.Json(AuthorizationServerMetadata(urls))).AllowAnonymous().ExcludeFromDescription();
            }
        }

        public static Dictionary<string, object> ProtectedResourceMetadata(McpOAuthUrls urls, bool viaPathBase = true)
        {
            return new Dictionary<string, object>
            {
                ["resource"] = urls.ResourceFor(viaPathBase),
                ["authorization_servers"] = new[] { urls.Issuer },
                ["scopes_supported"] = new[] { PersonalAccessTokenConstants.OAuthScopeRead, PersonalAccessTokenConstants.OAuthScopeWrite },
                ["bearer_methods_supported"] = new[] { "header" },
                ["resource_name"] = "Simoona",
            };
        }

        public static Dictionary<string, object> AuthorizationServerMetadata(McpOAuthUrls urls)
        {
            return new Dictionary<string, object>
            {
                ["issuer"] = urls.Issuer,
                ["authorization_endpoint"] = urls.AuthorizationEndpoint,
                ["token_endpoint"] = urls.TokenEndpoint,
                ["registration_endpoint"] = urls.RegistrationEndpoint,
                ["response_types_supported"] = new[] { "code" },
                ["response_modes_supported"] = new[] { "query" },
                ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
                ["code_challenge_methods_supported"] = new[] { "S256" },
                ["token_endpoint_auth_methods_supported"] = new[] { "none", "client_secret_post", "client_secret_basic" },
                ["scopes_supported"] = new[] { PersonalAccessTokenConstants.OAuthScopeRead, PersonalAccessTokenConstants.OAuthScopeWrite },
                ["client_id_metadata_document_supported"] = true,
                ["authorization_response_iss_parameter_supported"] = true,
            };
        }

        private static void AddOAuth(IServiceCollection services, IConfiguration configuration)
        {
            if (!McpOAuthUrls.TryCreate(configuration["ApiUrl"], configuration["ClientUrl"], out var urls))
            {
                return;
            }

            services.AddSingleton(urls);
            services.AddSingleton<McpOAuthProtector>();
            services.AddSingleton<McpOAuthClients>();

            // Client ID Metadata Documents come from URLs the client names: https only, no redirects, public addresses only.
            services.AddHttpClient(McpOAuthClients.MetadataHttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5))
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    ConnectCallback = McpOAuthClients.ConnectToPublicAddressAsync,
                    ConnectTimeout = TimeSpan.FromSeconds(5),
                });

            // Claude and similar services call the token endpoint for many users from shared addresses, so this
            // is roomier than the sign-in limit; the secrets it checks are far too long to guess anyway.
            var trustedClientIpSecret = configuration["TrustedClientIpSecret"];
            services.AddRateLimiter(options => options.AddPolicy(McpOAuthController.RateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    AuthRateLimit.PartitionKey(httpContext, trustedClientIpSecret),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
        }

        public static bool TryGetSelfBaseUrl(string apiUrl, out Uri baseUrl)
        {
            baseUrl = null;
            var trimmed = apiUrl?.Trim();
            if (string.IsNullOrEmpty(trimmed) ||
                !Uri.TryCreate(trimmed.TrimEnd('/') + "/", UriKind.Absolute, out var parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
            {
                return false;
            }

            baseUrl = parsed;
            return true;
        }

        /// <summary>The caller's own personal access token, forwarded only to this API's own address.</summary>
        public static SimoonaApiClient CreateApiClient(IServiceProvider services)
        {
            var http = services.GetRequiredService<IHttpClientFactory>().CreateClient(SelfClientName);
            var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
            if (!string.IsNullOrEmpty(authorization) &&
                AuthenticationHeaderValue.TryParse(authorization, out var header) &&
                string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) &&
                PersonalAccessTokenFormat.HasPrefix(header.Parameter))
            {
                http.DefaultRequestHeaders.Authorization = header;
            }

            return new SimoonaApiClient(http);
        }

        private static async Task OfferCallersToolsAsync(HttpContext context, McpServerOptions options, CancellationToken cancellationToken)
        {
            var toolSet = context.RequestServices.GetRequiredService<HostedMcpToolSet>();
            var userId = context.User.Identity.GetUserId();
            var permissions = string.IsNullOrEmpty(userId)
                ? Array.Empty<string>()
                : await context.RequestServices.GetRequiredService<IPermissionService>()
                    .GetUserPermissionsAsync(userId, context.User.Identity.GetOrganizationId(), cancellationToken);

            var identity = HostedMcpToolSet.IdentityFor(context.User, permissions);
            context.Items[IdentityKey] = identity;
            options.ToolCollection = toolSet.For(identity, context.Request.Query["areas"].ToString());
        }
    }
}
