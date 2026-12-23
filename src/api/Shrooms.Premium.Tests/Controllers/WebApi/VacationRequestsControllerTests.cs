using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.Domain.Services.Vacations;
using Shrooms.Premium.Presentation.Api.Controllers.Vacations;
using Shrooms.Premium.Presentation.WebViewModels.Vacations;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.Controllers.WebApi
{
    [TestFixture]
    public class VacationRequestsControllerTests
    {
        private IVacationRequestListService _listService;
        private VacationRequestsController _sut;

        [SetUp]
        public void SetUp()
        {
            _listService = Substitute.For<IVacationRequestListService>();

            _sut = new VacationRequestsController(
                Substitute.For<IVacationRequestService>(),
                _listService,
                Substitute.For<IHolidayService>(),
                Substitute.For<IParentalEntitlementService>());
            _sut.SetUpControllerForTesting();
        }

        // The sidebar asks on every page render, and most people manage nobody.
        [Test]
        public async Task TeamSummary_WithoutDirectReports_DoesNotCountRequests()
        {
            _listService.HasDirectReportsAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>()).Returns(false);

            var summary = (await _sut.TeamSummary()).GetContent<VacationTeamSummaryViewModel>();

            Assert.Multiple(() =>
            {
                Assert.That(summary.IsManager, Is.False);
                Assert.That(summary.PendingCount, Is.Zero);
            });
            await _listService.DidNotReceive().GetPendingTeamCountAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task TeamSummary_WithDirectReports_ReturnsTheirPendingCount()
        {
            _listService.HasDirectReportsAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>()).Returns(true);
            _listService.GetPendingTeamCountAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>()).Returns(3);

            var summary = (await _sut.TeamSummary()).GetContent<VacationTeamSummaryViewModel>();

            Assert.Multiple(() =>
            {
                Assert.That(summary.IsManager, Is.True);
                Assert.That(summary.PendingCount, Is.EqualTo(3));
            });
        }

        // A closed browser tab cancels the request; both lookups stop with it.
        [Test]
        public async Task TeamSummary_PassesTheTokenToBothLookups()
        {
            using var source = new CancellationTokenSource();
            _listService.HasDirectReportsAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>()).Returns(true);

            await _sut.TeamSummary(source.Token);

            await _listService.Received(1).HasDirectReportsAsync(
                Arg.Is<UserAndOrganizationDto>(u => u.OrganizationId == 1 && u.UserId == "1"), source.Token);
            await _listService.Received(1).GetPendingTeamCountAsync(
                Arg.Is<UserAndOrganizationDto>(u => u.OrganizationId == 1 && u.UserId == "1"), source.Token);
        }
    }
}
