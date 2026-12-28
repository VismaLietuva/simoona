using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Premium.DataTransferObjects.Models.Vacations;
using Shrooms.Premium.Domain.Services.Vacations;
using Shrooms.Premium.Presentation.Api.Controllers.Vacations;
using Shrooms.Premium.Presentation.WebViewModels.Vacations;
using Shrooms.Presentation.Api.Controllers;

namespace Shrooms.Tests.Controllers.WebApi
{
    /// <summary>Actions that treat a caller differently because of how they signed in.</summary>
    [TestFixture]
    public class PersonalAccessTokenCallerTests
    {
        private static readonly Claim Impersonation = new Claim(WebApiConstants.ClaimUserImpersonation, true.ToString());
        private static readonly Claim Token = new Claim(PersonalAccessTokenConstants.ClaimTokenId, "7");
        private static readonly Claim Stamp = new Claim(WebApiConstants.ClaimSessionStamp, "current");

        [Test]
        public async Task An_Impersonating_Administrator_Cannot_Create_A_Token()
        {
            var tokens = Substitute.For<IPersonalAccessTokenService>();
            var controller = new PersonalAccessTokenController(tokens, Stamps()) { ControllerContext = SignedIn(Impersonation) };

            var result = await controller.Create(new NewPersonalAccessTokenDto { Name = "laptop", ExpiresInDays = 90 });

            Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            await tokens.DidNotReceiveWithAnyArgs().CreateAsync(default, default, default);
        }

        [Test]
        public async Task A_Normal_Session_Can_Create_A_Token()
        {
            var tokens = Substitute.For<IPersonalAccessTokenService>();
            var controller = new PersonalAccessTokenController(tokens, Stamps()) { ControllerContext = SignedIn(Stamp) };

            await controller.Create(new NewPersonalAccessTokenDto { Name = "laptop", ExpiresInDays = 90 });

            await tokens.ReceivedWithAnyArgs(1).CreateAsync(default, default, default);
        }

        [TestCase("before-the-reset")]
        [TestCase(null)]
        public async Task A_Session_From_Before_A_Password_Reset_Cannot_Create_A_Token(string stamp)
        {
            var tokens = Substitute.For<IPersonalAccessTokenService>();
            var claims = stamp == null ? System.Array.Empty<Claim>() : new[] { new Claim(WebApiConstants.ClaimSessionStamp, stamp) };
            var controller = new PersonalAccessTokenController(tokens, Stamps()) { ControllerContext = SignedIn(claims) };

            var result = await controller.Create(new NewPersonalAccessTokenDto { Name = "laptop", ExpiresInDays = 90 });

            Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            await tokens.DidNotReceiveWithAnyArgs().CreateAsync(default, default, default);
        }

        [TestCase("approved")]
        [TestCase("rejected")]
        public async Task A_Token_Can_Decide_A_Vacation_Request(string status)
        {
            var requests = Substitute.For<IVacationRequestService>();

            await Vacations(requests, Token).EditRequest(3, new VacationAdminPatchViewModel { Status = status });

            await requests.Received(1).AdminEditAsync(3, Arg.Is<VacationAdminPatchDto>(p => p.Status == status), Arg.Any<Shrooms.Contracts.DataTransferObjects.UserAndOrganizationDto>());
        }

        [Test]
        public async Task A_Token_Cannot_Change_Anything_Else_About_A_Vacation_Request()
        {
            var requests = Substitute.For<IVacationRequestService>();
            var controller = Vacations(requests, Token);
            var patches = new[]
            {
                new VacationAdminPatchViewModel { Status = "approved", DateFrom = "2026-12-01" },
                new VacationAdminPatchViewModel { Status = "approved", DateTo = "2026-12-31" },
                new VacationAdminPatchViewModel { Status = "approved", Type = "unpaid" },
                new VacationAdminPatchViewModel { Status = "approved", Note = string.Empty },
                new VacationAdminPatchViewModel { Status = "cancelled" },
                new VacationAdminPatchViewModel { Status = "pending" },
                new VacationAdminPatchViewModel { Note = "x" },
                new VacationAdminPatchViewModel(),
            };

            foreach (var patch in patches)
            {
                Assert.That(((ObjectResult)await controller.EditRequest(3, patch)).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            }

            await requests.DidNotReceiveWithAnyArgs().AdminEditAsync(default, default, default);
        }

        [Test]
        public async Task An_Administrators_Session_Can_Still_Edit_The_Whole_Request()
        {
            var requests = Substitute.For<IVacationRequestService>();

            await Vacations(requests).EditRequest(3, new VacationAdminPatchViewModel { DateFrom = "2026-12-01", Note = "moved" });

            await requests.ReceivedWithAnyArgs(1).AdminEditAsync(default, default, default);
        }

        private static ISessionStampService Stamps()
        {
            var stamps = Substitute.For<ISessionStampService>();
            stamps.IsCurrentAsync("current", Arg.Is<UserAndOrganizationDto>(user => user.UserId == "user" && user.OrganizationId == 1)).Returns(true);
            return stamps;
        }

        private static VacationsAdministrationController Vacations(IVacationRequestService requests, params Claim[] claims)
        {
            return new VacationsAdministrationController(requests, null, null, null, null, null, null, null, null) { ControllerContext = SignedIn(claims) };
        }

        private static ControllerContext SignedIn(params Claim[] claims)
        {
            var identity = new ClaimsIdentity(claims, "Bearer");
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, "user"));
            identity.AddClaim(new Claim(WebApiConstants.ClaimOrganizationId, "1"));
            return new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        }
    }
}
