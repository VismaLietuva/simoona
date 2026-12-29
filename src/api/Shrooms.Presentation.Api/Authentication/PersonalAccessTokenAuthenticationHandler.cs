using System;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shrooms.Contracts.Constants;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Presentation.Api.Middlewares;

namespace Shrooms.Presentation.Api.Authentication
{
    /// <summary>
    /// Signs in <c>Authorization: Bearer smn_pat_...</c> requests. The principal gets the same claims a
    /// JWT sign-in gets (see UserClaimsFactory), so tenancy, PermissionAuthorize and CreatedBy work as
    /// usual, plus the token id and scope for PersonalAccessTokenGuardMiddleware.
    /// </summary>
    public class PersonalAccessTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        private const string BearerPrefix = "Bearer ";

        private readonly IConfiguration _configuration;

        public PersonalAccessTokenAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            IConfiguration configuration)
            : base(options, logger, encoder)
        {
            _configuration = configuration;
        }

        /// <summary>Chooses between this scheme and JWT bearer for the request (Program.cs).</summary>
        public static bool CarriesToken(HttpRequest request)
        {
            return TryReadToken(request, out _);
        }

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!TryReadToken(Request, out var token))
            {
                return AuthenticateResult.NoResult();
            }

            if (!PersonalAccessTokenFormat.TryGetTenant(token, out var tenant) ||
                !MultiTenancyMiddleware.IsConfiguredTenant(_configuration, tenant))
            {
                return Reject();
            }

            // The token rows live in the tenant's own database. The per-request DbContext takes its
            // connection from Items["tenantName"] (Program.cs) and is first resolved below, so this has
            // to be set before anything asks for it. MultiTenancyMiddleware later sets the same value
            // from the OrganizationName claim, which is checked against the tenant further down.
            Context.Items["tenantName"] = tenant;

            var owner = await Context.RequestServices
                .GetRequiredService<IPersonalAccessTokenService>()
                .AuthenticateAsync(token, Context.RequestAborted);

            if (owner == null)
            {
                return Reject();
            }

            var claims = await Context.RequestServices.GetRequiredService<IUserClaimsFactory>().CreateAsync(owner.User);

            var organizationName = claims.First(claim => claim.Type == WebApiConstants.ClaimOrganizationName).Value;
            if (!string.Equals(organizationName.ToLowerInvariant(), tenant, StringComparison.Ordinal))
            {
                Logger.LogWarning("Personal access token {TokenId} names tenant {Tenant} but its owner belongs to {Organization}", owner.TokenId, tenant, organizationName);
                return Reject();
            }

            claims.Add(new Claim(PersonalAccessTokenConstants.ClaimTokenId, owner.TokenId.ToString(CultureInfo.InvariantCulture)));
            claims.Add(new Claim(PersonalAccessTokenConstants.ClaimScope, owner.Scope.ToString()));

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
        }

        private static bool TryReadToken(HttpRequest request, out string token)
        {
            token = null;

            var header = request.Headers.Authorization.ToString();
            if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var value = header.Substring(BearerPrefix.Length).Trim();
            if (!PersonalAccessTokenFormat.HasPrefix(value))
            {
                return false;
            }

            token = value;
            return true;
        }

        private AuthenticateResult Reject()
        {
            Logger.LogWarning("Personal access token rejected for {Path} from {Ip}", Request.Path, Context.Connection.RemoteIpAddress);
            return AuthenticateResult.Fail("Invalid personal access token");
        }
    }
}
