using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Presentation.Api.McpHosting;
using Simoona.Mcp.Access;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class HostedMcpTests
    {
        private static readonly HostedMcpToolSet ToolSet = new HostedMcpToolSet();

        private static readonly string[] AllPermissions = typeof(Permissions.Basic).GetFields()
            .Concat(typeof(Permissions.Admin).GetFields())
            .Select(f => (string)f.GetRawConstantValue())
            .ToArray();

        [Test]
        public void A_Read_Write_Token_With_Every_Permission_Gets_Every_Tool()
        {
            var names = ToolSet.Names(TokenUser("ReadWrite"), AllPermissions, string.Empty);

            Assert.That(names.Count, Is.EqualTo(ToolSet.Count));
        }

        [Test]
        public void A_Read_Only_Token_Gets_No_Write_Tools()
        {
            var names = ToolSet.Names(TokenUser("ReadOnly"), AllPermissions, string.Empty);

            Assert.That(names, Does.Contain("list_feed_posts").And.Contain("whoami"));
            Assert.That(names, Does.Not.Contain("create_post").And.Not.Contain("give_kudos").And.Not.Contain("approve_kudos"));
        }

        [Test]
        public void Permissions_Decide_The_Tools()
        {
            var names = ToolSet.Names(TokenUser("ReadWrite"), new[] { "KUDOS_BASIC" }, string.Empty);

            Assert.That(names, Does.Contain("give_kudos").And.Contain("whoami"));
            Assert.That(names, Does.Not.Contain("create_post").And.Not.Contain("approve_kudos"));
        }

        [Test]
        public void The_Areas_Query_Keeps_Only_Those_Areas_And_Whoami()
        {
            var names = ToolSet.Names(TokenUser("ReadWrite"), AllPermissions, "kudos, books");

            Assert.That(names, Does.Contain("give_kudos").And.Contain("search_books").And.Contain("whoami"));
            Assert.That(names, Does.Not.Contain("create_post").And.Not.Contain("create_event"));
        }

        [Test]
        public void A_Caller_Without_A_Personal_Access_Token_Gets_Nothing()
        {
            var jwtUser = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "u1") }, "Bearer"));

            Assert.That(ToolSet.Names(jwtUser, AllPermissions, string.Empty), Is.Empty);
            Assert.That(HostedMcpToolSet.IdentityFor(jwtUser, AllPermissions), Is.Null);
            Assert.That(ToolSet.For(null, string.Empty).Count, Is.Zero);
        }

        [Test]
        public void For_Builds_A_Fresh_Collection_Per_Caller()
        {
            var writer = ToolSet.For(HostedMcpToolSet.IdentityFor(TokenUser("ReadWrite"), AllPermissions), string.Empty);
            var reader = ToolSet.For(HostedMcpToolSet.IdentityFor(TokenUser("ReadOnly"), AllPermissions), string.Empty);

            Assert.That(writer.Count, Is.GreaterThan(reader.Count));
            Assert.That(writer.TryGetPrimitive("create_post", out _), Is.True);
            Assert.That(reader.TryGetPrimitive("create_post", out _), Is.False);
        }

        [Test]
        public void Every_Tool_Class_Can_Be_Created_From_The_Endpoints_Services()
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Authorization = "Bearer smn_pat_test_" + new string('a', 64);
            context.Items[HostedMcpExtensions.IdentityKey] = HostedMcpToolSet.IdentityFor(TokenUser("ReadWrite"), AllPermissions);
            using var provider = HostedServices(context);
            using var scope = provider.CreateScope();

            foreach (var type in ToolSet.ToolTypes)
            {
                Assert.That(ActivatorUtilities.CreateInstance(scope.ServiceProvider, type), Is.Not.Null, type.Name);
            }
        }

        [Test]
        public void The_Identity_Is_Only_There_While_An_Mcp_Request_Is_Served()
        {
            using var provider = HostedServices(new DefaultHttpContext());
            using var scope = provider.CreateScope();

            Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<SimoonaIdentity>());
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not a url")]
        [TestCase("ftp://api.example.com")]
        [TestCase("/api")]
        public void Self_Url_Must_Be_An_Absolute_Http_Address(string apiUrl)
        {
            Assert.That(HostedMcpExtensions.TryGetSelfBaseUrl(apiUrl, out _), Is.False);
        }

        [TestCase("http://localhost:50321", "http://localhost:50321/")]
        [TestCase("https://api.example.com/api", "https://api.example.com/api/")]
        [TestCase(" https://api.example.com/api/ ", "https://api.example.com/api/")]
        public void Self_Url_Gets_A_Trailing_Slash(string apiUrl, string expected)
        {
            Assert.That(HostedMcpExtensions.TryGetSelfBaseUrl(apiUrl, out var baseUrl), Is.True);
            Assert.That(baseUrl.ToString(), Is.EqualTo(expected));
        }

        [Test]
        public void The_Api_Client_Forwards_The_Callers_Personal_Access_Token()
        {
            var token = "smn_pat_test_" + new string('a', 64);

            var http = HttpClientFor("Bearer " + token);

            Assert.That(http.DefaultRequestHeaders.Authorization?.Scheme, Is.EqualTo("Bearer"));
            Assert.That(http.DefaultRequestHeaders.Authorization?.Parameter, Is.EqualTo(token));
            Assert.That(http.BaseAddress, Is.EqualTo(new Uri("https://api.example.com/api/")));
        }

        [TestCase(null)]
        [TestCase("Bearer eyJhbGciOiJIUzI1NiJ9.e30.sig")]
        [TestCase("Basic dXNlcjpwYXNz")]
        public void The_Api_Client_Forwards_Nothing_But_A_Personal_Access_Token(string authorization)
        {
            Assert.That(HttpClientFor(authorization).DefaultRequestHeaders.Authorization, Is.Null);
        }

        private static HttpClient HttpClientFor(string authorization)
        {
            var context = new DefaultHttpContext();
            if (authorization != null)
            {
                context.Request.Headers.Authorization = authorization;
            }

            using var provider = HostedServices(context);

            var client = HostedMcpExtensions.CreateApiClient(provider);
            var field = typeof(Simoona.Mcp.SimoonaApiClient).GetField("_http", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            return (HttpClient)field!.GetValue(client);
        }

        private static ServiceProvider HostedServices(HttpContext context)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { ["ApiUrl"] = "https://api.example.com/api" })
                .Build();
            var services = new ServiceCollection().AddLogging();
            services.AddHostedMcp(configuration);
            services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
            return services.BuildServiceProvider();
        }

        private static ClaimsPrincipal TokenUser(string scope)
        {
            return new ClaimsPrincipal(new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, "u1"),
                    new Claim(ClaimTypes.Name, "ona@example.com"),
                    new Claim(WebApiConstants.ClaimOrganizationId, "1"),
                    new Claim(WebApiConstants.ClaimOrganizationName, "test"),
                    new Claim(PersonalAccessTokenConstants.ClaimTokenId, "7"),
                    new Claim(PersonalAccessTokenConstants.ClaimScope, scope),
                },
                PersonalAccessTokenConstants.AuthenticationScheme));
        }
    }
}
