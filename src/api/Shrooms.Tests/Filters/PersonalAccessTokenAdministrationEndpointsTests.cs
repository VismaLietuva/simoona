using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NUnit.Framework;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Tests.Filters
{
    /// <summary>
    /// Personal access tokens may not write to endpoints only administrators can use, except the ones the
    /// MCP tools call. This pins that list, so a token can never quietly do more than the tools.
    /// </summary>
    [TestFixture]
    public class PersonalAccessTokenAdministrationEndpointsTests
    {
        // Administration writes the MCP tools make (Simoona.Mcp.Core/Tools), with the tool that makes each.
        // A new tool calling an administration write endpoint needs [AllowPersonalAccessToken] there and a line here.
        private static readonly (string Method, string Route, string Tool)[] ToolAdministrationWrites =
        {
            ("PUT", "ApplicationUser/ConfirmUser", "confirm_user"),
            ("POST", "Book/Create", "create_book"),
            ("PUT", "FeatureFlag/{}", "set_feature_flag"),
            ("POST", "Groups/Approve", "approve_group"),
            ("POST", "GroupTypes/Create", "create_group_type"),
            ("POST", "Kudos/ApproveKudos", "approve_kudos"),
            ("POST", "Kudos/CreateType", "create_kudos_type"),
            ("POST", "Kudos/RejectKudos", "reject_kudos"),
            ("POST", "Project/Create", "create_project"),
            ("POST", "ServiceRequests/CreateCategory", "create_service_request_category"),
            ("PUT", "Vacations/Administration/Requests/{}", "review_vacation_request"),
            ("POST", "VideoType/Create", "create_video_type"),
        };

        [Test]
        public void Every_Administration_Write_A_Tool_Makes_Is_Open_To_Tokens()
        {
            var actions = Actions().ToList();
            foreach (var (method, route, tool) in ToolAdministrationWrites)
            {
                var action = actions.SingleOrDefault(a => a.Method == method && string.Equals(a.Route, route, StringComparison.OrdinalIgnoreCase));

                Assert.That(action.Action, Is.Not.Null, $"{method} {route} ({tool}) matches no controller action");
                Assert.That(RequiresAdministration(action), Is.True, $"{method} {route} ({tool}) no longer needs an administration permission: drop it here");
                Assert.That(AllowsTokens(action), Is.True, $"{method} {route} ({tool}) needs [AllowPersonalAccessToken]");
            }
        }

        [Test]
        public void No_Other_Administration_Write_Is_Open_To_Tokens()
        {
            var allowed = Actions()
                .Where(a => a.Method != "GET" && RequiresAdministration(a) && AllowsTokens(a))
                .Select(a => $"{a.Controller.Name}.{a.Action.Name}")
                .Distinct()
                .OrderBy(name => name)
                .ToList();

            Assert.That(allowed, Is.EqualTo(new[]
            {
                "BookController.AddBook",
                "FeatureFlagController.Update",
                "GroupsController.Approve",
                "GroupTypesController.Create",
                "KudosController.ApproveKudos",
                "KudosController.CreateType",
                "KudosController.RejectKudos",
                "ProjectController.NewProject",
                "ServiceRequestsController.CreateCategory",
                "UserDeprecatedController.ConfirmUser",
                "VacationsAdministrationController.EditRequest",
                "VideoTypeController.Create",
            }));
        }

        [TestCase(typeof(RolesController), "Post")]
        [TestCase(typeof(RolesController), "Put")]
        [TestCase(typeof(RolesController), "Delete")]
        [TestCase(typeof(UserDeprecatedController), "DeleteUser")]
        [TestCase(typeof(OrganizationController), "Put")]
        public void Tokens_Cannot_Change_Roles_Users_Or_The_Organization(Type controller, string action)
        {
            var method = controller.GetMethods().Single(m => m.Name == action && m.GetCustomAttributes<HttpMethodAttribute>().Any());
            var entry = (method.GetCustomAttributes<HttpMethodAttribute>().First().HttpMethods.First(), string.Empty, controller, method);

            Assert.That(RequiresAdministration(entry), Is.True);
            Assert.That(AllowsTokens(entry), Is.False);
        }

        // These let an administrator edit anyone but check that inside the action, so no attribute gives them away.
        // With them a token could hand out roles, or move an account to another address and reset its password.
        [TestCase("PutExams")]
        [TestCase("PutJobInfo")]
        [TestCase("PutPersonalInfo")]
        [TestCase("PutOfficeInfo")]
        [TestCase("PutShroomsInfo")]
        public void Tokens_Cannot_Edit_User_Profiles(string action)
        {
            var method = typeof(UserDeprecatedController).GetMethod(action);

            Assert.That(method.GetCustomAttribute<DisallowPersonalAccessTokenAttribute>(), Is.Not.Null);
        }

        // An action with a route and no verb also answers GET, which read-only tokens may use.
        [Test]
        public void Actions_Without_A_Verb_Only_Read()
        {
            var verbless = Controllers()
                .SelectMany(controller => controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(action => action.GetCustomAttributes<RouteAttribute>().Any() && !action.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Where(action => !action.Name.StartsWith("Get", StringComparison.Ordinal))
                .Select(action => $"{action.DeclaringType.Name}.{action.Name}");

            Assert.That(verbless, Is.Empty, "give a writing action its [HttpPost], [HttpPut] or [HttpDelete]");
        }

        private static bool RequiresAdministration((string Method, string Route, Type Controller, MethodInfo Action) entry)
        {
            return entry.Controller.GetCustomAttributes<PermissionAuthorizeAttribute>(true)
                .Concat(entry.Action.GetCustomAttributes<PermissionAuthorizeAttribute>(true))
                .Any(attribute => attribute.RequiresAdministrationPermission);
        }

        private static bool AllowsTokens((string Method, string Route, Type Controller, MethodInfo Action) entry)
        {
            return entry.Action.GetCustomAttribute<AllowPersonalAccessTokenAttribute>() != null;
        }

        private static IEnumerable<Type> Controllers()
        {
            var assemblies = new[]
            {
                typeof(McpOAuthController).Assembly,
                typeof(Shrooms.Presentation.Common.Controllers.Kudos.KudosController).Assembly,
                typeof(Shrooms.Premium.Presentation.Api.Controllers.EventController).Assembly,
            };
            return assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
                .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract);
        }

        // Attribute-routed actions of every assembly the API takes controllers from, with {parameters} written {}.
        private static IEnumerable<(string Method, string Route, Type Controller, MethodInfo Action)> Actions()
        {
            foreach (var controller in Controllers())
            {
                var classRoutes = controller.GetCustomAttributes<RouteAttribute>(true).Select(route => route.Template).DefaultIfEmpty(string.Empty).ToList();
                foreach (var action in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    var actionRoutes = action.GetCustomAttributes<RouteAttribute>(true).Select(route => route.Template).ToList();
                    foreach (var http in action.GetCustomAttributes<HttpMethodAttribute>(true))
                    {
                        var templates = http.Template != null ? new List<string> { http.Template } : actionRoutes.DefaultIfEmpty(string.Empty).ToList();
                        foreach (var method in http.HttpMethods)
                        {
                            foreach (var template in templates)
                            {
                                foreach (var classRoute in classRoutes)
                                {
                                    yield return (method, Combine(classRoute, template, controller, action), controller, action);
                                }
                            }
                        }
                    }
                }
            }
        }

        private static string Combine(string classRoute, string template, Type controller, MethodInfo action)
        {
            var path = template.StartsWith("~/", StringComparison.Ordinal) || template.StartsWith('/')
                ? template.TrimStart('~', '/')
                : string.Join('/', new[] { classRoute, template }.Where(part => !string.IsNullOrEmpty(part)));
            path = path.Replace("[controller]", controller.Name.Replace("Controller", string.Empty), StringComparison.OrdinalIgnoreCase)
                .Replace("[action]", action.Name, StringComparison.OrdinalIgnoreCase);
            return Regex.Replace(path, @"\{[^}]*\}", "{}").Trim('/');
        }
    }
}
