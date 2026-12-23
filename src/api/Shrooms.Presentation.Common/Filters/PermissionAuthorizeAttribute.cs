// <copyright file="PermissionAuthorizeAttribute.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Presentation.Common.Helpers;

namespace Shrooms.Presentation.Common.Filters
{
    public class PermissionAuthorizeAttribute : Attribute, IAuthorizationFilter
    {
        private readonly List<string> permissions;

        public PermissionAuthorizeAttribute(string permission = null)
        {
            this.permissions = new List<string>();
            if (permission != null)
            {
                this.permissions.Add(permission);
            }
        }

        public PermissionAuthorizeAttribute(params string[] permissions)
        {
            this.permissions = permissions.ToList();
        }

        public string Permission { get; set; }

        // Any-of set: user is permitted if they hold at least one of these,
        // in addition to satisfying Permission / the AND-list. Use when an
        // endpoint is legitimately callable through more than one permission
        // (e.g. GET /Kudos/GetKudosTypes is used by both the kudosify modal
        // — BasicPermissions.Kudos — and the admin panel —
        // AdministrationPermissions.Kudos).
        public string[] AnyOf { get; set; }

        // Route value or query parameter holding a user id. A caller acting on
        // their own record by it passes without the permissions, so a role that
        // leaves a module out still lets people see and edit themselves.
        public string OwnUserIdParameter { get; set; }

        /// <summary>
        /// Only someone with an administration permission passes: one is required outright, or every
        /// alternative in AnyOf is one. PersonalAccessTokenGuardMiddleware keeps tokens away from such
        /// endpoints' writes unless the action allows them.
        /// </summary>
        public bool RequiresAdministrationPermission =>
            this.permissions.Append(this.Permission).Any(IsAdministrationPermission) ||
            (this.AnyOf != null && this.AnyOf.Length > 0 && this.AnyOf.All(IsAdministrationPermission));

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            if (!context.HttpContext.User.Identity.IsAuthenticated)
            {
                context.Result = new UnauthorizedResult();
                return;
            }

            var permissionService = context.HttpContext.RequestServices.GetService<IPermissionService>();

            if (permissionService == null)
            {
                context.Result = new ObjectResult("Missing permission") { StatusCode = 403 };
                return;
            }

            var userAndOrg = new UserAndOrganizationDto
            {
                UserId = context.HttpContext.User.Identity.GetUserId(),
                OrganizationId = context.HttpContext.User.Identity.GetOrganizationId(),
            };

            if (this.OwnUserIdParameter != null && !string.IsNullOrEmpty(userAndOrg.UserId) &&
                string.Equals(this.OwnUserId(context), userAndOrg.UserId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var isPermitted = this.permissions.All(p => permissionService.UserHasPermission(userAndOrg, p))
                && (this.Permission == null || permissionService.UserHasPermission(userAndOrg, this.Permission))
                && (this.AnyOf == null || this.AnyOf.Length == 0 || this.AnyOf.Any(p => permissionService.UserHasPermission(userAndOrg, p)));

            if (!isPermitted)
            {
                context.Result = new ObjectResult("Missing permission") { StatusCode = 403 };
            }
        }

        private static bool IsAdministrationPermission(string permission)
        {
            return permission != null && permission.EndsWith("_ADMINISTRATION", StringComparison.Ordinal);
        }

        private string OwnUserId(AuthorizationFilterContext context)
        {
            if (context.RouteData.Values.TryGetValue(this.OwnUserIdParameter, out var routeValue))
            {
                return routeValue?.ToString();
            }

            return context.HttpContext.Request.Query[this.OwnUserIdParameter].FirstOrDefault();
        }
    }
}
