using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Enums;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Runs after authentication for requests signed in with a personal access token: refuses
    /// endpoints marked DisallowPersonalAccessToken, refuses writes to endpoints only administrators
    /// may use unless the action is marked AllowPersonalAccessToken (the ones MCP tools call), keeps
    /// read-only tokens to GET and HEAD, and logs every call (token, user, method, path, status) so
    /// admin work done through tokens is traceable.
    /// </summary>
    public class PersonalAccessTokenGuardMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<PersonalAccessTokenGuardMiddleware> _logger;

        public PersonalAccessTokenGuardMiddleware(RequestDelegate next, ILogger<PersonalAccessTokenGuardMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var tokenId = context.User.FindFirstValue(PersonalAccessTokenConstants.ClaimTokenId);
            if (tokenId == null)
            {
                await _next(context);
                return;
            }

            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

            var endpoint = context.GetEndpoint();
            var policy = endpoint?.Metadata.GetMetadata<IPersonalAccessTokenPolicy>();
            if (policy != null && !policy.AllowsPersonalAccessToken)
            {
                await RefuseAsync(context, tokenId, userId, "Personal access tokens cannot call this endpoint");
                return;
            }

            // A leaked administrator's token must not be able to do more than the MCP tools do: no role,
            // user, office or organization changes through it. Reads stay open.
            if (policy == null &&
                !IsSafeMethod(context.Request.Method) &&
                endpoint?.Metadata.GetOrderedMetadata<PermissionAuthorizeAttribute>().Any(attribute => attribute.RequiresAdministrationPermission) == true)
            {
                await RefuseAsync(context, tokenId, userId, "Personal access tokens cannot change this administration setting");
                return;
            }

            if (!AllowsMethod(context.User.FindFirstValue(PersonalAccessTokenConstants.ClaimScope), context.Request.Method) &&
                endpoint?.Metadata.GetMetadata<PersonalAccessTokenAnyMethodAttribute>() == null)
            {
                await RefuseAsync(context, tokenId, userId, "This personal access token is read-only");
                return;
            }

            try
            {
                await _next(context);
            }
            finally
            {
                _logger.LogInformation(
                    "Personal access token {TokenId} of user {UserId}: {Method} {Path} answered {StatusCode}",
                    tokenId,
                    userId,
                    context.Request.Method,
                    context.Request.Path,
                    context.Response.StatusCode);
            }
        }

        /// <summary>An unreadable scope counts as read-only.</summary>
        public static bool AllowsMethod(string scope, string method)
        {
            if (Enum.TryParse<PersonalAccessTokenScope>(scope, out var parsed) && parsed == PersonalAccessTokenScope.ReadWrite)
            {
                return true;
            }

            return IsSafeMethod(method);
        }

        private static bool IsSafeMethod(string method)
        {
            return HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
        }

        private async Task RefuseAsync(HttpContext context, string tokenId, string userId, string message)
        {
            _logger.LogWarning(
                "Personal access token {TokenId} of user {UserId} refused: {Method} {Path} ({Reason})",
                tokenId,
                userId,
                context.Request.Method,
                context.Request.Path,
                message);

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                errorCode = ErrorCodes.PersonalAccessTokenNotAllowed,
                errorMessage = message
            }));
        }
    }
}
