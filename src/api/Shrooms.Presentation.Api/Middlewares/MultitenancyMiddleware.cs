using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Shrooms.Contracts.Constants;

namespace Shrooms.Presentation.Api.Middlewares
{
    public class MultiTenancyMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly IConfiguration _configuration;

        public MultiTenancyMiddleware(RequestDelegate next, IConfiguration configuration)
        {
            _next = next;
            _configuration = configuration;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var requestPath = "/" + context.Request.Path.ToString().TrimStart('/');

            if (requestPath.StartsWith("/signin-google", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/signin-facebook", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/signin-microsoft", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/healthz", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/hangfire", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/.well-known/", StringComparison.OrdinalIgnoreCase) ||
                IsAnonymousOAuthEndpoint(requestPath))
            {
                await _next(context);
                return;
            }

            var tenantKey = ExtractTenant(context);

            if (string.IsNullOrEmpty(tenantKey))
            {
                context.Response.StatusCode = 401;
                return;
            }

            if (!TryFindTenant(out var tenantName, tenantKey))
            {
                await ReturnInvalidOrganizationResponseAsync(context);
                return;
            }

            context.Items["tenantName"] = tenantName;

            try
            {
                await _next(context);
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>
        /// The MCP OAuth endpoints that run before any organization is known. The token endpoint picks the
        /// tenant from the code or refresh token itself. Exact paths only: authorize/request and
        /// authorize/decision are signed in and need the tenant from the token claim.
        /// </summary>
        private static bool IsAnonymousOAuthEndpoint(string requestPath)
        {
            var path = requestPath.TrimEnd('/');
            return string.Equals(path, "/oauth/authorize", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, "/oauth/register", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, "/oauth/token", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractTenant(HttpContext context)
        {
            var tenantKey = default(string);
            var requestPath = "/" + context.Request.Path.ToString().TrimStart('/');

            if (requestPath.StartsWith("/storage", StringComparison.OrdinalIgnoreCase))
            {
                var parts = requestPath.Split('/');
                tenantKey = parts.Length > 2 ? parts[2] : null;
            }
            else if (context.User != null &&
                context.User.Identity.IsAuthenticated &&
                context.User.Claims.Any(x => x.Type == "OrganizationName"))
            {
                tenantKey = context.User.Claims.First(x => x.Type == "OrganizationName").Value.ToLowerInvariant();
            }
            else if (requestPath.StartsWith("/token", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/externaljobs", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/externalpremiumjobs", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/ExternalLogin", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/RegisterExternal", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/InternalLogins", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/UserInfo", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/Register", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/ResetPassword", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/RequestPasswordReset", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/Account/VerifyEmail", StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith("/bookmobile", StringComparison.OrdinalIgnoreCase))
            {
                var organizationFromHeader = context.Request.Headers["Organization"].FirstOrDefault();
                var organizationFromUri = context.Request.Query["organization"].FirstOrDefault();

                tenantKey = organizationFromHeader ?? organizationFromUri;
            }

            return tenantKey;
        }

        private static async Task ReturnInvalidOrganizationResponseAsync(HttpContext context)
        {
            context.Response.StatusCode = 400;
            context.Response.ContentType = "application/json";
            var responseBody = new
            {
                errorCode = ErrorCodes.InvalidOrganization,
                errorMessage = "Invalid organization"
            };
            await context.Response.WriteAsync(JsonSerializer.Serialize(responseBody));
        }

        private bool TryFindTenant(out string tenantName, string tenantKey)
        {
            if (IsConfiguredTenant(_configuration, tenantKey))
            {
                tenantName = tenantKey;
                return true;
            }

            tenantName = null;
            return false;
        }

        /// <summary>Registered in Organizations and has a connection string. Also used by the anonymous storage paths.</summary>
        public static bool IsConfiguredTenant(IConfiguration configuration, string tenantKey)
        {
            if (string.IsNullOrEmpty(tenantKey))
            {
                return false;
            }

            var organizationsEntry = configuration[$"Organizations:{tenantKey}"];
            var connStr = configuration.GetConnectionString(tenantKey);
            return organizationsEntry != null && !string.IsNullOrWhiteSpace(connStr);
        }
    }
}