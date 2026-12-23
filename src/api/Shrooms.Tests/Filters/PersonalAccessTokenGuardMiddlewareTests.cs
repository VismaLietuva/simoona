using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Enums;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Api.Middlewares;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Tests.Filters
{
    [TestFixture]
    public class PersonalAccessTokenGuardMiddlewareTests
    {
        private bool _nextCalled;
        private PersonalAccessTokenGuardMiddleware _middleware;

        [SetUp]
        public void SetUp()
        {
            _nextCalled = false;
            _middleware = new PersonalAccessTokenGuardMiddleware(
                context =>
                {
                    _nextCalled = true;
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    return Task.CompletedTask;
                },
                NullLogger<PersonalAccessTokenGuardMiddleware>.Instance);
        }

        [Test]
        public async Task Lets_Requests_Without_A_Token_Through_Even_On_Disallowed_Endpoints()
        {
            var context = Context(HttpMethods.Post, scope: null, disallowed: true);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [TestCase(PersonalAccessTokenScope.ReadOnly)]
        [TestCase(PersonalAccessTokenScope.ReadWrite)]
        public async Task Refuses_Disallowed_Endpoints_Whatever_The_Scope(PersonalAccessTokenScope scope)
        {
            var context = Context(HttpMethods.Get, scope.ToString(), disallowed: true);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(await BodyAsync(context), Does.Contain(ErrorCodes.PersonalAccessTokenNotAllowed.ToString()));
        }

        [TestCase("POST")]
        [TestCase("PUT")]
        [TestCase("PATCH")]
        [TestCase("DELETE")]
        public async Task Keeps_Read_Only_Tokens_Away_From_Writes(string method)
        {
            var context = Context(method, PersonalAccessTokenScope.ReadOnly.ToString(), disallowed: false);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        }

        [Test]
        public async Task Lets_Read_Only_Tokens_Post_To_Endpoints_That_Enforce_The_Scope_Themselves()
        {
            var context = Context(HttpMethods.Post, PersonalAccessTokenScope.ReadOnly.ToString(), disallowed: false, anyMethod: true);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [TestCase("GET")]
        [TestCase("HEAD")]
        public async Task Lets_Read_Only_Tokens_Read(string method)
        {
            var context = Context(method, PersonalAccessTokenScope.ReadOnly.ToString(), disallowed: false);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public async Task Lets_Read_Write_Tokens_Write()
        {
            var context = Context(HttpMethods.Post, PersonalAccessTokenScope.ReadWrite.ToString(), disallowed: false);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [TestCase("POST")]
        [TestCase("PUT")]
        [TestCase("DELETE")]
        public async Task Keeps_Read_Write_Tokens_Away_From_Administration_Writes(string method)
        {
            var context = Context(method, PersonalAccessTokenScope.ReadWrite.ToString(), disallowed: false, permission: AdministrationPermissions.Role);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(await BodyAsync(context), Does.Contain(ErrorCodes.PersonalAccessTokenNotAllowed.ToString()));
        }

        [Test]
        public async Task Lets_Tokens_Read_Administration_Endpoints()
        {
            var context = Context(HttpMethods.Get, PersonalAccessTokenScope.ReadOnly.ToString(), disallowed: false, permission: AdministrationPermissions.Role);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public async Task Lets_Tokens_Write_To_Administration_Endpoints_That_Allow_Them()
        {
            var context = Context(
                HttpMethods.Post, PersonalAccessTokenScope.ReadWrite.ToString(), disallowed: false, reopened: true, permission: AdministrationPermissions.Kudos);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public async Task Lets_Tokens_Write_Where_A_Basic_Permission_Is_Enough()
        {
            var context = Context(HttpMethods.Post, PersonalAccessTokenScope.ReadWrite.ToString(), disallowed: false, permission: BasicPermissions.Kudos);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public async Task Leaves_Session_Sign_Ins_Alone_On_Administration_Writes()
        {
            var context = Context(HttpMethods.Delete, scope: null, disallowed: false, permission: AdministrationPermissions.Role);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public void An_Administration_Permission_Is_One_Required_Outright_Or_Every_Alternative()
        {
            Assert.That(new PermissionAuthorizeAttribute(AdministrationPermissions.Role).RequiresAdministrationPermission, Is.True);
            Assert.That(new PermissionAuthorizeAttribute { Permission = AdministrationPermissions.Role }.RequiresAdministrationPermission, Is.True);
            Assert.That(new PermissionAuthorizeAttribute { AnyOf = new[] { AdministrationPermissions.Kudos } }.RequiresAdministrationPermission, Is.True);
            Assert.That(
                new PermissionAuthorizeAttribute { AnyOf = new[] { BasicPermissions.Kudos, AdministrationPermissions.Kudos } }.RequiresAdministrationPermission,
                Is.False,
                "a basic permission is enough there");
            Assert.That(new PermissionAuthorizeAttribute(BasicPermissions.Kudos).RequiresAdministrationPermission, Is.False);
            Assert.That(new PermissionAuthorizeAttribute().RequiresAdministrationPermission, Is.False);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Admin")]
        public void Treats_An_Unreadable_Scope_As_Read_Only(string scope)
        {
            Assert.That(PersonalAccessTokenGuardMiddleware.AllowsMethod(scope, HttpMethods.Post), Is.False);
            Assert.That(PersonalAccessTokenGuardMiddleware.AllowsMethod(scope, HttpMethods.Get), Is.True);
        }

        [Test]
        public async Task Lets_Tokens_Into_An_Action_Reopened_Inside_A_Disallowed_Controller()
        {
            var context = Context(HttpMethods.Get, PersonalAccessTokenScope.ReadOnly.ToString(), disallowed: true, reopened: true);

            await _middleware.InvokeAsync(context);

            Assert.That(_nextCalled, Is.True);
        }

        [Test]
        public void Account_UserInfo_Is_The_Only_Reopened_Account_Action()
        {
            var reopened = typeof(AccountController).GetMethods()
                .Where(m => m.GetCustomAttribute<AllowPersonalAccessTokenAttribute>() != null)
                .Select(m => m.Name);

            Assert.That(reopened, Is.EqualTo(new[] { nameof(AccountController.GetUserInfo) }));
        }

        [TestCase(typeof(AccountController))]
        [TestCase(typeof(PersonalAccessTokenController))]
        [TestCase(typeof(McpAccessController))]
        public void Credential_Controllers_Refuse_Tokens(System.Type controller)
        {
            Assert.That(controller.GetCustomAttribute<DisallowPersonalAccessTokenAttribute>(), Is.Not.Null);
        }

        [TestCase(typeof(UserDeprecatedController), "Impersonate")]
        [TestCase(typeof(UserDeprecatedController), "RevertImpersonate")]
        [TestCase(typeof(UserController), "LoginsUnlink")]
        public void Credential_Actions_Refuse_Tokens(System.Type controller, string action)
        {
            var method = controller.GetMethods().Single(m => m.Name == action);

            Assert.That(method.GetCustomAttribute<DisallowPersonalAccessTokenAttribute>(), Is.Not.Null);
        }

        private static HttpContext Context(string method, string scope, bool disallowed, bool reopened = false, bool anyMethod = false, string permission = null)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = method;
            context.Request.Path = "/Some/Endpoint";
            context.Response.Body = new MemoryStream();

            if (scope != null)
            {
                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, "user"),
                    new Claim(PersonalAccessTokenConstants.ClaimTokenId, "7"),
                    new Claim(PersonalAccessTokenConstants.ClaimScope, scope),
                };
                context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, PersonalAccessTokenConstants.AuthenticationScheme));
            }

            // Controller metadata comes first and action metadata after it, as in ASP.NET Core routing.
            var items = new System.Collections.Generic.List<object>();
            if (permission != null)
            {
                items.Add(new PermissionAuthorizeAttribute { Permission = permission });
            }

            if (disallowed)
            {
                items.Add(new DisallowPersonalAccessTokenAttribute());
            }

            if (reopened)
            {
                items.Add(new AllowPersonalAccessTokenAttribute());
            }

            if (anyMethod)
            {
                items.Add(new PersonalAccessTokenAnyMethodAttribute());
            }

            var metadata = new EndpointMetadataCollection(items);
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadata, "test"));

            return context;
        }

        private static async Task<string> BodyAsync(HttpContext context)
        {
            context.Response.Body.Position = 0;
            using var reader = new StreamReader(context.Response.Body);
            return await reader.ReadToEndAsync();
        }
    }
}
