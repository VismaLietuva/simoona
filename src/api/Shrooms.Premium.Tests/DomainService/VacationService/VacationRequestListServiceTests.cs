using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Vacations;
using Shrooms.Premium.Domain.Services.Vacations;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService.VacationService
{
    // The two lookups behind /Vacations/TeamSummary, which the sidebar asks for on every page render.
    [TestFixture]
    public class VacationRequestListServiceTests
    {
        private static readonly UserAndOrganizationDto Manager = new UserAndOrganizationDto { OrganizationId = 1, UserId = "manager" };

        private DbSet<VacationRequest> _requestDbSet;
        private DbSet<ApplicationUser> _userDbSet;
        private VacationRequestListService _service;

        [SetUp]
        public void SetUp()
        {
            var uow = Substitute.For<IUnitOfWork2>();

            _requestDbSet = Substitute.For<DbSet<VacationRequest>, IQueryable<VacationRequest>, IAsyncEnumerable<VacationRequest>>();
            _requestDbSet.SetDbSetDataForAsync(new List<VacationRequest>
            {
                Request(1, "manager", VacationRequestStatus.Pending),
                Request(1, "manager", VacationRequestStatus.Pending),
                Request(1, "manager", VacationRequestStatus.Approved),
                Request(1, "someone else", VacationRequestStatus.Pending),
                Request(2, "manager", VacationRequestStatus.Pending)
            });
            uow.GetDbSet<VacationRequest>().Returns(_requestDbSet);

            _userDbSet = Substitute.For<DbSet<ApplicationUser>, IQueryable<ApplicationUser>, IAsyncEnumerable<ApplicationUser>>();
            _userDbSet.SetDbSetDataForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "report", OrganizationId = 1, ManagerId = "manager" },
                new ApplicationUser { Id = "manager", OrganizationId = 1 }
            });
            uow.GetDbSet<ApplicationUser>().Returns(_userDbSet);

            _service = new VacationRequestListService(uow, Substitute.For<IHolidayService>());
        }

        [Test]
        public async Task GetPendingTeamCountAsync_CountsPendingRequestsOfDirectReportsInTheOrganization()
        {
            Assert.That(await _service.GetPendingTeamCountAsync(Manager), Is.EqualTo(2));
        }

        [Test]
        public async Task HasDirectReportsAsync_IsTrueOnlyForSomeoneOthersReportTo()
        {
            var forManager = await _service.HasDirectReportsAsync(Manager);
            var forReport = await _service.HasDirectReportsAsync(new UserAndOrganizationDto { OrganizationId = 1, UserId = "report" });

            Assert.Multiple(() =>
            {
                Assert.That(forManager, Is.True);
                Assert.That(forReport, Is.False);
            });
        }

        [Test]
        public async Task GetPendingTeamCountAsync_RequestAborted_StopsTheQuery()
        {
            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _service.GetPendingTeamCountAsync(Manager, new CancellationToken(true)));
        }

        [Test]
        public async Task HasDirectReportsAsync_RequestAborted_StopsTheQuery()
        {
            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _service.HasDirectReportsAsync(Manager, new CancellationToken(true)));
        }

        private static VacationRequest Request(int organizationId, string managerId, VacationRequestStatus status)
        {
            return new VacationRequest
            {
                OrganizationId = organizationId,
                Status = status,
                Employee = new ApplicationUser { ManagerId = managerId }
            };
        }
    }
}
