using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.McpOAuth;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Presentation.Api.McpHosting;
using Shrooms.Presentation.Api.McpHosting.OAuth;
using Shrooms.Presentation.Api.Middlewares;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Helpers;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Shrooms.Presentation.Api.Controllers
{
    /// <summary>
    /// The OAuth 2.1 authorization server in front of the hosted MCP endpoint, so MCP clients that sign in with
    /// OAuth (Claude's custom connectors, Claude Code, ...) can connect without a pasted token:
    /// register (RFC 7591) → authorize (PKCE S256) → the web app's consent page → decision → token.
    /// The issued access token is a personal access token of kind OAuth, so it signs in exactly like one.
    /// Only singletons are injected: the token endpoint must pick the tenant database before anything opens it.
    /// </summary>
    [Route("oauth")]
    public class McpOAuthController : BaseController
    {
        public const string RateLimitPolicy = "McpOAuth";

        private static readonly TimeSpan RequestLifetime = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
        private const int MaxStateLength = 512;
        private const int MaxBodyBytes = 16 * 1024;

        /// <summary>Redirect hosts of apps people commonly connect; any other web address gets a warning on the consent page.</summary>
        private static readonly string[] KnownRedirectHosts = { "claude.ai", "claude.com", "chatgpt.com" };

        private readonly McpOAuthUrls _urls;
        private readonly McpOAuthProtector _protector;
        private readonly McpOAuthClients _clients;
        private readonly IConfiguration _configuration;

        public McpOAuthController(McpOAuthUrls urls, McpOAuthProtector protector, McpOAuthClients clients, IConfiguration configuration)
        {
            _urls = urls;
            _protector = protector;
            _clients = clients;
            _configuration = configuration;
        }

        [AllowAnonymous]
        [HttpPost]
        [Route("register")]
        [EnableRateLimiting(RateLimitPolicy)]
        [RequestSizeLimit(MaxBodyBytes)]
        public IActionResult Register([FromBody] RegistrationRequest request)
        {
            if (request == null)
            {
                return OAuthError("invalid_client_metadata", "The registration must be a JSON object.");
            }

            var (client, secret, error, description) = _clients.Register(
                request.RedirectUris, request.ClientName, request.ClientUri, request.TokenEndpointAuthMethod, request.GrantTypes, request.ResponseTypes);
            if (error != null)
            {
                return OAuthError(error, description);
            }

            var response = new Dictionary<string, object>
            {
                ["client_id"] = client.ClientId,
                ["client_id_issued_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["client_name"] = client.Name,
                ["redirect_uris"] = client.RedirectUris,
                ["grant_types"] = new[] { "authorization_code", "refresh_token" },
                ["response_types"] = new[] { "code" },
                ["token_endpoint_auth_method"] = client.TokenEndpointAuthMethod,
            };
            if (secret != null)
            {
                response["client_secret"] = secret;
                response["client_secret_expires_at"] = 0;
            }

            return Json(StatusCodes.Status201Created, response, noStore: true);
        }

        [AllowAnonymous]
        [HttpGet]
        [Route("authorize")]
        [EnableRateLimiting(RateLimitPolicy)]
        public async Task<IActionResult> Authorize(CancellationToken cancellationToken = default)
        {
            var query = Request.Query;
            var client = await _clients.ResolveAsync(query["client_id"].ToString(), cancellationToken);
            if (client == null)
            {
                return ClientProblem("Unknown client. Register the client first, or give a valid Client ID Metadata Document URL.");
            }

            // Never redirect to an address the client did not register (RFC 6749 §4.1.2.1).
            var redirectUri = query["redirect_uri"].ToString();
            if (string.IsNullOrEmpty(redirectUri) && client.RedirectUris.Count == 1)
            {
                redirectUri = client.RedirectUris[0];
            }

            if (!client.RedirectUris.Any(registered => McpOAuthClients.RedirectMatches(registered, redirectUri)))
            {
                return ClientProblem("The redirect_uri is not registered for this client.");
            }

            // Anyone can register a client, so a malformed request is answered here rather than redirected
            // to the client's address (RFC 9700 §4.11.2): otherwise this endpoint would be an open redirect.
            var state = query["state"].ToString();
            if (state.Length > MaxStateLength)
            {
                return OAuthError("invalid_request", "The state is too long.");
            }

            if (query["response_type"].ToString() != "code")
            {
                return OAuthError("unsupported_response_type", "Only the code response type is supported.");
            }

            var challenge = query["code_challenge"].ToString();
            if (query["code_challenge_method"].ToString() != "S256" || !IsPkceValue(challenge, exactLength: 43))
            {
                return OAuthError("invalid_request", "PKCE with code_challenge_method=S256 is required.");
            }

            var resource = query["resource"].ToString();
            if (!string.IsNullOrEmpty(resource) && !_urls.IsOurResource(resource))
            {
                return OAuthError("invalid_target", $"The resource must be {_urls.Resource}.");
            }

            var pending = new PendingRequest
            {
                ClientId = client.ClientId,
                ClientName = client.Name,
                ClientUri = client.Uri,
                RedirectUri = redirectUri,
                CodeChallenge = challenge,
                State = state,
                RequestedScope = RequestedScope(query["scope"].ToString()),
            };

            var consent = QueryHelpers.AddQueryString(_urls.ConsentPage, "request", _protector.Protect(McpOAuthProtector.RequestPurpose, pending, RequestLifetime));
            return Redirect(consent);
        }

        [Authorize]
        [DisallowPersonalAccessToken]
        [HttpGet]
        [Route("authorize/request")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PendingRequestInfo(string request, CancellationToken cancellationToken = default)
        {
            if (!_protector.TryUnprotect<PendingRequest>(McpOAuthProtector.RequestPurpose, request, out var pending))
            {
                return OAuthError("invalid_request", "This sign-in request has expired or is not valid.");
            }

            var hasAccess = await HttpContext.RequestServices.GetRequiredService<IMcpAccessService>().HasAccessAsync(GetUserAndOrganization(), cancellationToken);
            var redirect = new Uri(pending.RedirectUri);
            return Json(StatusCodes.Status200OK, new Dictionary<string, object>
            {
                ["clientName"] = pending.ClientName,
                ["clientUri"] = SameSite(pending.ClientUri, redirect) ? pending.ClientUri : null,
                ["redirectHost"] = redirect.Host,
                ["redirectWarning"] = NeedsRedirectWarning(redirect),
                ["requestedScope"] = pending.RequestedScope.ToString(),
                ["hasMcpAccess"] = hasAccess,
            });
        }

        [Authorize]
        [DisallowPersonalAccessToken]
        [HttpPost]
        [Route("authorize/decision")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Decision([FromBody] DecisionRequest decision)
        {
            if (decision == null || !_protector.TryUnprotect<PendingRequest>(McpOAuthProtector.RequestPurpose, decision.Request, out var pending))
            {
                return OAuthError("invalid_request", "This sign-in request has expired or is not valid.");
            }

            if (!decision.Approve)
            {
                return RedirectUrl(WithParameters(pending.RedirectUri, ErrorParameters("access_denied", "The user denied access.", pending.State)));
            }

            // The connection outlives the impersonation and is logged as the user, so it would hide who acts.
            if (User.IsImpersonated())
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { ErrorCode = ErrorCodes.PersonalAccessTokenWhileImpersonating, ErrorMessage = "Apps cannot be connected while impersonating a user" });
            }

            // Same as for a token: a session from before a password reset must not make a connection that outlives it.
            var user = GetUserAndOrganization();
            var sessionStamp = User.GetSessionStamp();
            if (!await HttpContext.RequestServices.GetRequiredService<ISessionStampService>().IsCurrentAsync(sessionStamp, user))
            {
                return Unauthorized(new { ErrorCode = ErrorCodes.PersonalAccessTokenSessionOutdated, ErrorMessage = "Sign in again to connect an app" });
            }

            if (!await HttpContext.RequestServices.GetRequiredService<IMcpAccessService>().HasAccessAsync(user))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { ErrorCode = ErrorCodes.McpAccessNotGranted, ErrorMessage = "An administrator has not given this user MCP access" });
            }

            // At most what the app asked for, and what the user picked.
            var scope = Enum.IsDefined(typeof(PersonalAccessTokenScope), decision.Scope) && pending.RequestedScope == PersonalAccessTokenScope.ReadWrite
                ? decision.Scope
                : PersonalAccessTokenScope.ReadOnly;
            var code = new AuthorizationCode
            {
                ClientId = pending.ClientId,
                ClientName = pending.ClientName,
                RedirectUri = pending.RedirectUri,
                CodeChallenge = pending.CodeChallenge,
                Scope = scope,
                UserId = user.UserId,
                OrganizationId = user.OrganizationId,
                TenantKey = HttpContext.GetRequestedTenant(),
                CodeId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
                SessionStamp = sessionStamp,
            };

            var parameters = new Dictionary<string, string>
            {
                ["code"] = _protector.Protect(McpOAuthProtector.CodePurpose, code, CodeLifetime),
                ["iss"] = _urls.Issuer,
            };
            if (!string.IsNullOrEmpty(pending.State))
            {
                parameters["state"] = pending.State;
            }

            return RedirectUrl(WithParameters(pending.RedirectUri, parameters));
        }

        [AllowAnonymous]
        [HttpPost]
        [Route("token")]
        [EnableRateLimiting(RateLimitPolicy)]
        [RequestSizeLimit(MaxBodyBytes)]
        [Consumes("application/x-www-form-urlencoded")]
        public async Task<IActionResult> Token(CancellationToken cancellationToken = default)
        {
            // Authentication has already run, and a Bearer header naming a tenant points this request's
            // database at that tenant. Clients authenticate here with Basic or in the form, never Bearer.
            var authorization = Request.Headers.Authorization.ToString();
            if (!string.IsNullOrEmpty(authorization) && !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                return OAuthError("invalid_client", "Authenticate the client with HTTP Basic or in the form.", StatusCodes.Status401Unauthorized);
            }

            var form = await Request.ReadFormAsync(cancellationToken);
            var (clientId, clientSecret, _) = ClientCredentials(form);
            var client = await _clients.ResolveAsync(clientId, cancellationToken);
            if (client == null)
            {
                return OAuthError("invalid_client", "Unknown client.", StatusCodes.Status401Unauthorized);
            }

            if (client.IsConfidential && (clientSecret == null || !FixedTimeEquals(PersonalAccessTokenFormat.Hash(clientSecret), client.SecretHash)))
            {
                return OAuthError("invalid_client", "Client authentication failed.", StatusCodes.Status401Unauthorized);
            }

            if (!client.IsConfidential && !string.IsNullOrEmpty(clientSecret))
            {
                return OAuthError("invalid_client", "This client was registered without a secret.", StatusCodes.Status401Unauthorized);
            }

            return form["grant_type"].ToString() switch
            {
                "authorization_code" => await RedeemCodeAsync(form, client),
                "refresh_token" => await RefreshAsync(form, client),
                _ => OAuthError("unsupported_grant_type", "Use authorization_code or refresh_token."),
            };
        }

        public static string GrantedScope(PersonalAccessTokenScope scope)
        {
            return scope == PersonalAccessTokenScope.ReadWrite
                ? $"{PersonalAccessTokenConstants.OAuthScopeRead} {PersonalAccessTokenConstants.OAuthScopeWrite}"
                : PersonalAccessTokenConstants.OAuthScopeRead;
        }

        public static PersonalAccessTokenScope RequestedScope(string scope)
        {
            return (scope ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(PersonalAccessTokenConstants.OAuthScopeWrite)
                ? PersonalAccessTokenScope.ReadWrite
                : PersonalAccessTokenScope.ReadOnly;
        }

        /// <summary>RFC 7636: BASE64URL(SHA256(verifier)) must equal the challenge.</summary>
        public static bool PkceMatches(string verifier, string challenge)
        {
            if (!IsPkceValue(verifier, exactLength: null) || verifier.Length < 43 || verifier.Length > 128)
            {
                return false;
            }

            var computed = System.Buffers.Text.Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            return FixedTimeEquals(computed, challenge);
        }

        private async Task<IActionResult> RedeemCodeAsync(IFormCollection form, McpOAuthClient client)
        {
            if (!_protector.TryUnprotect<AuthorizationCode>(McpOAuthProtector.CodePurpose, form["code"].ToString(), out var code) ||
                !string.Equals(code.ClientId, client.ClientId, StringComparison.Ordinal))
            {
                return OAuthError("invalid_grant", "The authorization code is not valid or has expired.");
            }

            if (!string.Equals(form["redirect_uri"].ToString(), code.RedirectUri, StringComparison.Ordinal))
            {
                return OAuthError("invalid_grant", "The redirect_uri does not match the authorization request.");
            }

            if (!PkceMatches(form["code_verifier"].ToString(), code.CodeChallenge))
            {
                return OAuthError("invalid_grant", "The code_verifier does not match the code_challenge.");
            }

            var resource = form["resource"].ToString();
            if (!string.IsNullOrEmpty(resource) && !_urls.IsOurResource(resource))
            {
                return OAuthError("invalid_target", $"The resource must be {_urls.Resource}.");
            }

            if (!UseTenant(code.TenantKey))
            {
                return OAuthError("invalid_grant", "The authorization code is not valid.");
            }

            var result = await HttpContext.RequestServices.GetRequiredService<IMcpOAuthGrantService>().IssueAsync(new McpOAuthAuthorization
            {
                UserId = code.UserId,
                OrganizationId = code.OrganizationId,
                TenantKey = code.TenantKey,
                ClientId = code.ClientId,
                ClientName = code.ClientName,
                Scope = code.Scope,
                CodeId = code.CodeId,
                SessionStamp = code.SessionStamp,
            });

            return TokenResponse(result);
        }

        private async Task<IActionResult> RefreshAsync(IFormCollection form, McpOAuthClient client)
        {
            var refreshToken = form["refresh_token"].ToString();
            if (!PersonalAccessTokenFormat.TryGetRefreshTokenTenant(refreshToken, out var tenant) || !UseTenant(tenant))
            {
                return OAuthError("invalid_grant", "The refresh token is not valid.");
            }

            var result = await HttpContext.RequestServices.GetRequiredService<IMcpOAuthGrantService>().RefreshAsync(refreshToken, client.ClientId);
            return TokenResponse(result);
        }

        /// <summary>Points this request's DbContext at the tenant, as MultiTenancyMiddleware does for signed-in requests.</summary>
        private bool UseTenant(string tenant)
        {
            if (!MultiTenancyMiddleware.IsConfiguredTenant(_configuration, tenant))
            {
                return false;
            }

            // Something earlier in the request already chose a tenant, and the DbContext may already point
            // there. Never mix: a code or refresh token is only ever processed in its own tenant's database.
            if (HttpContext.Items.TryGetValue("tenantName", out var chosen) && chosen is string earlier && !string.IsNullOrEmpty(earlier) &&
                !string.Equals(earlier, tenant, StringComparison.Ordinal))
            {
                return false;
            }

            HttpContext.Items["tenantName"] = tenant;
            return true;
        }

        private IActionResult TokenResponse(McpOAuthGrantResult result)
        {
            if (!result.Succeeded)
            {
                return OAuthError(
                    result.Error,
                    result.ErrorDescription,
                    result.IsTemporary ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest);
            }

            return Json(StatusCodes.Status200OK, new Dictionary<string, object>
            {
                ["access_token"] = result.Tokens.AccessToken,
                ["token_type"] = "Bearer",
                ["expires_in"] = result.Tokens.ExpiresInSeconds,
                ["refresh_token"] = result.Tokens.RefreshToken,
                ["scope"] = GrantedScope(result.Tokens.Scope),
            }, noStore: true);
        }

        private (string ClientId, string ClientSecret, bool BasicUsed) ClientCredentials(IFormCollection form)
        {
            var header = Request.Headers.Authorization.ToString();
            if (header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
                    var separator = decoded.IndexOf(':');
                    if (separator > 0)
                    {
                        return (Uri.UnescapeDataString(decoded[..separator]), Uri.UnescapeDataString(decoded[(separator + 1)..]), true);
                    }
                }
                catch (FormatException)
                {
                }

                return (null, null, true);
            }

            var secret = form["client_secret"].ToString();
            return (form["client_id"].ToString(), string.IsNullOrEmpty(secret) ? null : secret, false);
        }

        /// <summary>
        /// Only an ordinary web address can be someone else's: a loopback or app-scheme redirect stays on the
        /// user's own device, and the known apps' hosts are recognised. Anything else is worth a second look.
        /// </summary>
        public static bool NeedsRedirectWarning(Uri redirect)
        {
            if (redirect.Scheme != Uri.UriSchemeHttps && redirect.Scheme != Uri.UriSchemeHttp)
            {
                return false;
            }

            if (redirect.IsLoopback)
            {
                return false;
            }

            return !KnownRedirectHosts.Any(host => string.Equals(redirect.Host, host, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The client's home page is shown only when it is the site the user is sent back to.</summary>
        public static bool SameSite(string clientUri, Uri redirect)
        {
            if (!Uri.TryCreate(clientUri, UriKind.Absolute, out var home))
            {
                return false;
            }

            return string.Equals(home.Host, redirect.Host, StringComparison.OrdinalIgnoreCase) ||
                   redirect.Host.EndsWith("." + home.Host, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPkceValue(string value, int? exactLength)
        {
            if (string.IsNullOrEmpty(value) || (exactLength.HasValue && value.Length != exactLength.Value))
            {
                return false;
            }

            return value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '.' || c == '_' || c == '~');
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            return a != null && b != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
        }

        private Dictionary<string, string> ErrorParameters(string error, string description, string state)
        {
            var parameters = new Dictionary<string, string> { ["error"] = error, ["error_description"] = description, ["iss"] = _urls.Issuer };
            if (!string.IsNullOrEmpty(state))
            {
                parameters["state"] = state;
            }

            return parameters;
        }

        private static string WithParameters(string uri, IDictionary<string, string> parameters)
        {
            return QueryHelpers.AddQueryString(uri, parameters);
        }

        private IActionResult RedirectUrl(string url)
        {
            return Json(StatusCodes.Status200OK, new Dictionary<string, object> { ["redirectUrl"] = url }, noStore: true);
        }

        private IActionResult ClientProblem(string message)
        {
            return Json(StatusCodes.Status400BadRequest, new Dictionary<string, object> { ["error"] = "invalid_request", ["error_description"] = message });
        }

        private IActionResult OAuthError(string error, string description, int status = StatusCodes.Status400BadRequest)
        {
            return Json(status, new Dictionary<string, object> { ["error"] = error, ["error_description"] = description }, noStore: true);
        }

        private IActionResult Json(int status, object body, bool noStore = false)
        {
            if (noStore)
            {
                Response.Headers.CacheControl = "no-store";
                Response.Headers.Pragma = "no-cache";
            }

            return new ContentResult { StatusCode = status, ContentType = "application/json", Content = JsonSerializer.Serialize(body) };
        }

        public sealed class RegistrationRequest
        {
            [JsonProperty("redirect_uris")]
            public List<string> RedirectUris { get; set; }

            [JsonProperty("client_name")]
            public string ClientName { get; set; }

            [JsonProperty("client_uri")]
            public string ClientUri { get; set; }

            [JsonProperty("token_endpoint_auth_method")]
            public string TokenEndpointAuthMethod { get; set; }

            [JsonProperty("grant_types")]
            public List<string> GrantTypes { get; set; }

            [JsonProperty("response_types")]
            public List<string> ResponseTypes { get; set; }
        }

        public sealed class DecisionRequest
        {
            public string Request { get; set; }

            public bool Approve { get; set; }

            public PersonalAccessTokenScope Scope { get; set; }
        }

        private sealed class PendingRequest
        {
            public string ClientId { get; set; }

            public string ClientName { get; set; }

            public string ClientUri { get; set; }

            public string RedirectUri { get; set; }

            public string CodeChallenge { get; set; }

            public string State { get; set; }

            public PersonalAccessTokenScope RequestedScope { get; set; }
        }

        private sealed class AuthorizationCode
        {
            public string ClientId { get; set; }

            public string ClientName { get; set; }

            public string RedirectUri { get; set; }

            public string CodeChallenge { get; set; }

            public PersonalAccessTokenScope Scope { get; set; }

            public string UserId { get; set; }

            public int OrganizationId { get; set; }

            public string TenantKey { get; set; }

            public string CodeId { get; set; }

            public string SessionStamp { get; set; }
        }
    }
}
