using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Presentation.Api.Authentication;

namespace Shrooms.Tests.Filters
{
    [TestFixture]
    public class PersonalAccessTokenAuthenticationHandlerTests
    {
        private static readonly ApplicationUser Owner = new ApplicationUser { Id = "owner", UserName = "owner", OrganizationId = 1 };

        private IPersonalAccessTokenService _tokenService;
        private IUserClaimsFactory _claimsFactory;
        private IConfiguration _configuration;
        private string _organizationShortName;

        [SetUp]
        public void SetUp()
        {
            _tokenService = Substitute.For<IPersonalAccessTokenService>();
            _claimsFactory = Substitute.For<IUserClaimsFactory>();
            _organizationShortName = "Visma";
            _claimsFactory.CreateAsync(Arg.Any<ApplicationUser>()).Returns(_ => Task.FromResult(new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, Owner.Id),
                new Claim(WebApiConstants.ClaimOrganizationId, "1"),
                new Claim(WebApiConstants.ClaimOrganizationName, _organizationShortName),
            }));

            _configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Organizations:visma"] = "Visma",
                    ["ConnectionStrings:visma"] = "Server=.;Database=visma",
                })
                .Build();
        }

        [TestCase(null)]
        [TestCase("Bearer eyJhbGciOiJIUzI1NiJ9.e30.sig")]
        [TestCase("Basic dXNlcjpwYXNz")]
        public async Task Leaves_Other_Credentials_To_The_Other_Schemes(string header)
        {
            var (result, _) = await AuthenticateAsync(header);

            Assert.That(result.None, Is.True);
            Assert.That(PersonalAccessTokenAuthenticationHandler.CarriesToken(Request(header)), Is.False);
            await _tokenService.DidNotReceiveWithAnyArgs().AuthenticateAsync(default);
        }

        [Test]
        public async Task Signs_In_The_Owner_With_The_Token_Id_And_Scope()
        {
            var token = PersonalAccessTokenFormat.Create("visma");
            _tokenService.AuthenticateAsync(token, Arg.Any<CancellationToken>())
                .Returns(new PersonalAccessTokenOwner(Owner, 7, PersonalAccessTokenScope.ReadWrite));

            var (result, context) = await AuthenticateAsync("Bearer " + token);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(PersonalAccessTokenAuthenticationHandler.CarriesToken(context.Request), Is.True);
            var principal = result.Principal;
            Assert.That(principal.Identity.IsAuthenticated, Is.True);
            Assert.That(principal.FindFirstValue(ClaimTypes.NameIdentifier), Is.EqualTo(Owner.Id));
            Assert.That(principal.FindFirstValue(PersonalAccessTokenConstants.ClaimTokenId), Is.EqualTo("7"));
            Assert.That(principal.FindFirstValue(PersonalAccessTokenConstants.ClaimScope), Is.EqualTo("ReadWrite"));
            Assert.That(context.Items["tenantName"], Is.EqualTo("visma"));
        }

        [Test]
        public async Task Rejects_A_Token_For_A_Tenant_That_Is_Not_Configured_Without_Looking_It_Up()
        {
            var (result, context) = await AuthenticateAsync("Bearer " + PersonalAccessTokenFormat.Create("unknown"));

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Failure, Is.Not.Null);
            Assert.That(context.Items.ContainsKey("tenantName"), Is.False);
            await _tokenService.DidNotReceiveWithAnyArgs().AuthenticateAsync(default);
        }

        [Test]
        public async Task Rejects_A_Token_The_Service_Does_Not_Accept()
        {
            _tokenService.AuthenticateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((PersonalAccessTokenOwner)null);

            var (result, _) = await AuthenticateAsync("Bearer " + PersonalAccessTokenFormat.Create("visma"));

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Failure, Is.Not.Null);
        }

        [Test]
        public async Task Rejects_A_Token_Whose_Owner_Belongs_To_Another_Organization()
        {
            _organizationShortName = "Other";
            _tokenService.AuthenticateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new PersonalAccessTokenOwner(Owner, 7, PersonalAccessTokenScope.ReadOnly));

            var (result, _) = await AuthenticateAsync("Bearer " + PersonalAccessTokenFormat.Create("visma"));

            Assert.That(result.Succeeded, Is.False);
        }

        private static HttpRequest Request(string header)
        {
            var context = new DefaultHttpContext();
            if (header != null)
            {
                context.Request.Headers.Authorization = header;
            }

            return context.Request;
        }

        private async Task<(AuthenticateResult Result, HttpContext Context)> AuthenticateAsync(string authorizationHeader)
        {
            var services = new ServiceCollection()
                .AddSingleton(_tokenService)
                .AddSingleton(_claimsFactory)
                .BuildServiceProvider();

            var context = new DefaultHttpContext { RequestServices = services };
            if (authorizationHeader != null)
            {
                context.Request.Headers.Authorization = authorizationHeader;
            }

            var options = Substitute.For<IOptionsMonitor<AuthenticationSchemeOptions>>();
            options.Get(Arg.Any<string>()).Returns(new AuthenticationSchemeOptions());

            var handler = new PersonalAccessTokenAuthenticationHandler(options, NullLoggerFactory.Instance, UrlEncoder.Default, _configuration);
            var scheme = new AuthenticationScheme(PersonalAccessTokenConstants.AuthenticationScheme, null, typeof(PersonalAccessTokenAuthenticationHandler));
            await handler.InitializeAsync(scheme, context);

            return (await handler.AuthenticateAsync(), context);
        }
    }
}
