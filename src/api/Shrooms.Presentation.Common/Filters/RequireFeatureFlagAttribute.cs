using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Domain.Services.FeatureFlags;
using Shrooms.Presentation.Common.Helpers;

namespace Shrooms.Presentation.Common.Filters
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RequireFeatureFlagAttribute : Attribute, IAsyncAuthorizationFilter
    {
        private readonly string _name;

        public RequireFeatureFlagAttribute(string name)
        {
            _name = name;
        }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var identity = context.HttpContext.User.Identity;

            if (identity is not { IsAuthenticated: true })
            {
                context.Result = new UnauthorizedResult();
                return;
            }

            var userOrg = new UserAndOrganizationDto
            {
                UserId = identity.GetUserId(),
                OrganizationId = identity.GetOrganizationId()
            };

            var featureFlags = context.HttpContext.RequestServices.GetRequiredService<IFeatureFlagService>();

            if (!await featureFlags.IsEnabledAsync(_name, userOrg))
            {
                context.Result = new ObjectResult("Feature is off") { StatusCode = 403 };
            }
        }
    }
}
