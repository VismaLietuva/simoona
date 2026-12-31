using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Domain.Services.Email.ServiceRequest;
using Shrooms.Premium.Domain.Services.ServiceRequests;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService
{
    [TestFixture]
    public class ServiceRequestServiceTests
    {
        private IUnitOfWork2 _uow;
        private IServiceRequestService _serviceRequestService;
        private DbSet<ServiceRequest> _serviceRequestsDbSet;
        private DbSet<ServiceRequestComment> _serviceRequestCommentsDbSet;
        private DbSet<ServiceRequestCategory> _serviceRequestCategoryDbSet;
        private DbSet<ServiceRequestPriority> _serviceRequestPriorityDbSet;
        private DbSet<ServiceRequestStatus> _serviceRequestStatusDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private IPermissionService _permissionService;
        private IAsyncRunner _asyncRunner;

        [SetUp]
        public void Init()
        {
            _uow = Substitute.For<IUnitOfWork2>();

            _usersDbSet = Substitute.For<DbSet<ApplicationUser>, IQueryable<ApplicationUser>, IAsyncEnumerable<ApplicationUser>>();
            _uow.GetDbSet<ApplicationUser>().Returns(_usersDbSet);

            _serviceRequestsDbSet = Substitute.For<DbSet<ServiceRequest>, IQueryable<ServiceRequest>, IAsyncEnumerable<ServiceRequest>>();
            _uow.GetDbSet<ServiceRequest>().Returns(_serviceRequestsDbSet);

            _serviceRequestCommentsDbSet = Substitute.For<DbSet<ServiceRequestComment>, IQueryable<ServiceRequestComment>, IAsyncEnumerable<ServiceRequestComment>>();
            _uow.GetDbSet<ServiceRequestComment>().Returns(_serviceRequestCommentsDbSet);

            _serviceRequestCategoryDbSet = Substitute.For<DbSet<ServiceRequestCategory>, IQueryable<ServiceRequestCategory>, IAsyncEnumerable<ServiceRequestCategory>>();
            _uow.GetDbSet<ServiceRequestCategory>().Returns(_serviceRequestCategoryDbSet);

            _serviceRequestPriorityDbSet = Substitute.For<DbSet<ServiceRequestPriority>, IQueryable<ServiceRequestPriority>, IAsyncEnumerable<ServiceRequestPriority>>();
            _uow.GetDbSet<ServiceRequestPriority>().Returns(_serviceRequestPriorityDbSet);

            _serviceRequestStatusDbSet = Substitute.For<DbSet<ServiceRequestStatus>, IQueryable<ServiceRequestStatus>, IAsyncEnumerable<ServiceRequestStatus>>();
            _uow.GetDbSet<ServiceRequestStatus>().Returns(_serviceRequestStatusDbSet);

            _serviceRequestStatusDbSet.SetDbSetDataForAsync(new[] { new ServiceRequestStatus { Id = 3, Title = "Cancelled" } });

            _permissionService = Substitute.For<IPermissionService>();
            _asyncRunner = Substitute.For<IAsyncRunner>();
            _serviceRequestService = new ServiceRequestService(_uow, _permissionService, _asyncRunner);
        }

        // The service request list looks these up on every load.
        [Test]
        public async Task GetCategoriesAsync_RequestAborted_StopsTheQuery()
        {
            MockServiceRequestCategories();

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _serviceRequestService.GetCategoriesAsync(new CancellationToken(true)));
        }

        // The sidebar badge and the list heading: what the caller can see that is still being worked on.
        [Test]
        public async Task GetPendingCountAsync_Admin_CountsEveryOpenAndInProgressRequestOfTheOrganization()
        {
            MockRequestsForPendingCount();
            MockPermissioService();

            var count = await _serviceRequestService.GetPendingCountAsync(
                new UserAndOrganizationDto { OrganizationId = 1, UserId = "AdminId" });

            Assert.That(count, Is.EqualTo(4));
        }

        // Requests 1 and 3 are their own; request 2 is someone else's in a category nobody assigned them to.
        [Test]
        public async Task GetPendingCountAsync_RegularUser_CountsOnlyTheirOwnRequests()
        {
            MockRequestsForPendingCount();
            MockPermissioService();

            var count = await _serviceRequestService.GetPendingCountAsync(
                new UserAndOrganizationDto { OrganizationId = 1, UserId = "UserId" });

            Assert.That(count, Is.EqualTo(2));
        }

        // Requests 2 and 3 are in the category they are assigned to; they created none themselves.
        [Test]
        public async Task GetPendingCountAsync_Assignee_CountsRequestsInTheirCategories()
        {
            MockRequestsForPendingCount();

            var count = await _serviceRequestService.GetPendingCountAsync(
                new UserAndOrganizationDto { OrganizationId = 1, UserId = "AssigneeId" });

            Assert.That(count, Is.EqualTo(2));
        }

        [TestCase(null)]
        [TestCase(ServiceRequestCoachDecision.Approved)]
        public async Task GetPendingCountAsync_Coach_CountsCoacheesAdditionalHardwareRequests(ServiceRequestCoachDecision? decision)
        {
            var request = CoacheeRequest();
            request.CoachDecision = decision;

            Assert.That(await PendingCountForCoachAsync(request), Is.EqualTo(1));
        }

        [TestCase("Software", "CoachId", "Open")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "AnotherManager", "Open")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Cancelled")]
        public async Task GetPendingCountAsync_Coach_LeavesOutRequestsTheListDoesNotShowAsPending(string category, string managerId, string status)
        {
            Assert.That(await PendingCountForCoachAsync(CoacheeRequest(category, managerId, status)), Is.Zero);
        }

        [Test]
        public async Task GetPendingCountAsync_PassesTheTokenToThePermissionLookup()
        {
            MockRequestsForPendingCount();
            using var source = new CancellationTokenSource();
            var caller = new UserAndOrganizationDto { OrganizationId = 1, UserId = "UserId" };

            await _serviceRequestService.GetPendingCountAsync(caller, source.Token);

            await _permissionService.Received(1).UserHasPermissionAsync(caller, AdministrationPermissions.ServiceRequest, source.Token);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task GetPendingCountAsync_RequestAborted_StopsTheQuery(bool isAdmin)
        {
            MockRequestsForPendingCount();
            _permissionService
                .UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.ServiceRequest, Arg.Any<CancellationToken>())
                .Returns(isAdmin);

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _serviceRequestService.GetPendingCountAsync(
                    new UserAndOrganizationDto { OrganizationId = 1, UserId = "UserId" },
                    new CancellationToken(true)));
        }

        // The request's creator, an assignee of its category and an admin may comment.
        [TestCase("UserId")]
        [TestCase("AssigneeId")]
        [TestCase("AdminId")]
        public async Task Should_Return_Successfully_Created_Service_Request_Comment(string userId)
        {
            MockServiceRequests();
            MockCategoryWithAssignee();
            MockPermissioService();

            var comment = new ServiceRequestCommentDto
            {
                Content = "test content",
                ServiceRequestId = 1
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = userId
            };

            await _serviceRequestService.CreateCommentAsync(comment, userAndOrg);
            _serviceRequestCommentsDbSet.Received(1).Add(Arg.Any<ServiceRequestComment>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public async Task CreateCommentAsync_CallerCannotSeeTheRequest_Throws()
        {
            MockServiceRequests();
            MockCategoryWithAssignee();
            MockPermissioService();

            var comment = new ServiceRequestCommentDto { Content = "test content", ServiceRequestId = 1 };
            var userAndOrg = new UserAndOrganizationDto { OrganizationId = 1, UserId = "AnotherUserId" };

            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await _serviceRequestService.CreateCommentAsync(comment, userAndOrg));
            _serviceRequestCommentsDbSet.DidNotReceive().Add(Arg.Any<ServiceRequestComment>());
        }

        [Test]
        public async Task CreateCommentAsync_CallerIsTheRequestersCoachOnAnAdditionalHardwareRequest_AddsComment()
        {
            MockRequestWithCoach(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId");

            await _serviceRequestService.CreateCommentAsync(
                new ServiceRequestCommentDto { Content = "Approved", ServiceRequestId = 1 },
                new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" });

            _serviceRequestCommentsDbSet.Received(1).Add(Arg.Is<ServiceRequestComment>(c => c.EmployeeId == "CoachId"));
        }

        [TestCase("test1", "CoachId")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "SomeoneElse")]
        public async Task CreateCommentAsync_CallerIsNotTheCoachOfAnAdditionalHardwareRequest_Throws(string category, string managerId)
        {
            MockRequestWithCoach(category, managerId);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await _serviceRequestService.CreateCommentAsync(
                new ServiceRequestCommentDto { Content = "Approved", ServiceRequestId = 1 },
                new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" }));
            _serviceRequestCommentsDbSet.DidNotReceive().Add(Arg.Any<ServiceRequestComment>());
        }

        [Test]
        public async Task GetCategories_AdditionalHardware_IsNecessary()
        {
            MockCategoriesWithAdditionalHardware();

            var categories = await _serviceRequestService.GetCategoriesAsync();
            var additionalHardware = await _serviceRequestService.GetCategoryAsync(4);

            ClassicAssert.AreEqual(new[] { false, true, false, true }, categories.Select(c => c.IsNecessary).ToArray());
            ClassicAssert.IsTrue(additionalHardware.IsNecessary);
        }

        [Test]
        public async Task EditCategoryAsync_AdditionalHardware_KeepsItsName()
        {
            var category = MockCategoriesWithAdditionalHardware();
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser>().AsQueryable());

            await _serviceRequestService.EditCategoryAsync(
                new ServiceRequestCategoryDto { Id = 4, Name = "Gadgets", Assignees = new List<ApplicationUserMinimalDto>() },
                "AdminId");

            ClassicAssert.AreEqual(BusinessLayerConstants.AdditionalHardwareServiceCategory, category.Name);
        }

        [Test]
        public async Task DeleteCategoryAsync_AdditionalHardware_Throws()
        {
            MockCategoriesWithAdditionalHardware();

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.DeleteCategoryAsync(4, "AdminId"));
            _serviceRequestCategoryDbSet.DidNotReceive().Remove(Arg.Any<ServiceRequestCategory>());
        }

        [TestCase("Open")]
        [TestCase("In Progress")]
        public async Task GetTeamPendingCountAsync_CoacheesPendingHardwareRequest_IsCounted(string status)
        {
            ClassicAssert.AreEqual(1, await TeamPendingCountForCoachAsync(CoacheeRequest(status: status)));
        }

        [TestCase("Software", "CoachId", "Open", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "AnotherManager", "Open", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Done", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Cancelled", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Purchased", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Open", true)]
        public async Task GetTeamPendingCountAsync_RequestNotWaitingForTheCoach_IsNotCounted(string category, string managerId, string status, bool requesterIsDeleted)
        {
            var request = CoacheeRequest(category, managerId, status, requesterIsDeleted);

            ClassicAssert.AreEqual(0, await TeamPendingCountForCoachAsync(request));
        }

        [TestCase(ServiceRequestCoachDecision.Approved)]
        [TestCase(ServiceRequestCoachDecision.Rejected)]
        public async Task GetTeamPendingCountAsync_CoachHasDecided_IsNotCounted(ServiceRequestCoachDecision decision)
        {
            var request = CoacheeRequest();
            request.CoachDecision = decision;

            ClassicAssert.AreEqual(0, await TeamPendingCountForCoachAsync(request));
        }

        [Test]
        public async Task GetTeamPendingCountAsync_CoachHasOnlyCommented_IsCounted()
        {
            var coachComment = new ServiceRequestComment { ServiceRequestId = 1, EmployeeId = "CoachId" };

            ClassicAssert.AreEqual(1, await TeamPendingCountForCoachAsync(CoacheeRequest(), coachComment));
        }

        [Test]
        public async Task GetTeamPendingCountAsync_CallerCoachesNobody_ReturnsZero()
        {
            await TeamPendingCountForCoachAsync(CoacheeRequest());

            var count = await _serviceRequestService.GetTeamPendingCountAsync(new UserAndOrganizationDto { OrganizationId = 1, UserId = "NotACoach" });

            ClassicAssert.AreEqual(0, count);
        }

        [Test]
        public async Task GetIdsNeedingMyApprovalAsync_CoachDecides_FlagTurnsFalse()
        {
            var request = CoacheeRequest();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());
            var before = await IdsNeedingApprovalOfAsync("CoachId", 1);

            request.CoachDecision = ServiceRequestCoachDecision.Approved;
            var after = await IdsNeedingApprovalOfAsync("CoachId", 1);

            ClassicAssert.AreEqual(new[] { 1 }, before);
            ClassicAssert.IsEmpty(after);
        }

        [Test]
        public async Task GetIdsNeedingMyApprovalAsync_RequestIsDone_FlagTurnsFalse()
        {
            var request = CoacheeRequest();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());
            var before = await IdsNeedingApprovalOfAsync("CoachId", 1);

            request.Status = new ServiceRequestStatus { Title = "Done" };
            var after = await IdsNeedingApprovalOfAsync("CoachId", 1);

            ClassicAssert.AreEqual(new[] { 1 }, before);
            ClassicAssert.IsEmpty(after);
        }

        [TestCase("UserId")]
        [TestCase("OtherUserId")]
        public async Task GetIdsNeedingMyApprovalAsync_CallerIsTheOwnerOrNotTheCoach_ReturnsNothing(string callerId)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest() });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());

            ClassicAssert.IsEmpty(await IdsNeedingApprovalOfAsync(callerId, 1));
        }

        [Test]
        public async Task GetIdsNeedingMyApprovalAsync_ReturnsOnlyTheAskedIds()
        {
            var second = CoacheeRequest();
            second.Id = 2;
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest(), second });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());

            ClassicAssert.AreEqual(new[] { 2 }, await IdsNeedingApprovalOfAsync("CoachId", 2));
        }

        [TestCase(null, true)]
        [TestCase(ServiceRequestCoachDecision.Approved, false)]
        [TestCase(ServiceRequestCoachDecision.Rejected, false)]
        public async Task CanDecideAsCoachAsync_CoacheesPendingHardwareRequest_IsTrueUntilDecided(ServiceRequestCoachDecision? decision, bool expected)
        {
            var request = CoacheeRequest();
            request.CoachDecision = decision;
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            ClassicAssert.AreEqual(expected, await _serviceRequestService.CanDecideAsCoachAsync(1, Coach()));
        }

        [TestCase("Software", "CoachId", "Open", "CoachId")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "AnotherManager", "Open", "CoachId")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Done", "CoachId")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "CoachId", "Open", "UserId")]
        public async Task CanDecideAsCoachAsync_NotTheCoachOrNotPending_IsFalse(string category, string managerId, string status, string callerId)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest(category, managerId, status) });

            ClassicAssert.IsFalse(await _serviceRequestService.CanDecideAsCoachAsync(1, new UserAndOrganizationDto { OrganizationId = 1, UserId = callerId }));
        }

        [Test]
        public async Task CanDecideAsCoachAsync_RequestAborted_StopsTheQuery()
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest() });

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _serviceRequestService.CanDecideAsCoachAsync(1, Coach(), new CancellationToken(true)));
        }

        [TestCase(ServiceRequestCoachDecision.Approved)]
        [TestCase(ServiceRequestCoachDecision.Rejected)]
        public async Task SetCoachDecisionAsync_CoachDecides_StoresWhoAndWhenAndNotifies(ServiceRequestCoachDecision decision)
        {
            var request = CoacheeRequest();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            var notify = CaptureNotification();
            var before = DateTime.UtcNow;

            await _serviceRequestService.SetCoachDecisionAsync(1, decision, Coach());

            ClassicAssert.AreEqual(decision, request.CoachDecision);
            ClassicAssert.AreEqual("CoachId", request.CoachDecisionById);
            Assert.That(request.CoachDecisionAt, Is.InRange(before, DateTime.UtcNow));
            await _uow.Received(1).SaveChangesAsync(false);
            var notifier = Substitute.For<IServiceRequestNotificationService>();
            await notify()(notifier);
            await notifier.Received(1).NotifyAboutCoachDecisionAsync(1, decision, "CoachId");
        }

        [Test]
        public async Task SetCoachDecisionAsync_CoachRejects_CancelsTheRequest()
        {
            var request = CoacheeRequest();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            await _serviceRequestService.SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Rejected, Coach());

            ClassicAssert.AreEqual("Cancelled", request.Status.Title);
        }

        [Test]
        public async Task SetCoachDecisionAsync_CoachApproves_KeepsTheStatus()
        {
            var request = CoacheeRequest(status: "In Progress");
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            await _serviceRequestService.SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Approved, Coach());

            ClassicAssert.AreEqual("In Progress", request.Status.Title);
        }

        [TestCase(ServiceRequestCoachDecision.Approved, ServiceRequestCoachDecision.Rejected, "Open")]
        [TestCase(ServiceRequestCoachDecision.Rejected, ServiceRequestCoachDecision.Approved, "Cancelled")]
        [TestCase(ServiceRequestCoachDecision.Rejected, ServiceRequestCoachDecision.Approved, "Open")]
        public async Task SetCoachDecisionAsync_AnotherDecisionIsSaved_IsRefused(ServiceRequestCoachDecision saved, ServiceRequestCoachDecision next, string status)
        {
            var request = CoacheeRequest(status: status);
            request.CoachDecision = saved;
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _serviceRequestService.SetCoachDecisionAsync(1, next, Coach()));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestCoachDecisionIsFinal, exception.ErrorCode);
            ClassicAssert.AreEqual(saved, request.CoachDecision);
            ClassicAssert.AreEqual(status, request.Status.Title);
            await _uow.DidNotReceiveWithAnyArgs().SaveChangesAsync(default(bool));
        }

        [TestCase(ServiceRequestCoachDecision.Approved)]
        [TestCase(ServiceRequestCoachDecision.Rejected)]
        public async Task SetCoachDecisionAsync_SameDecisionTwice_KeepsTheFirstAndNotifiesOnce(ServiceRequestCoachDecision decision)
        {
            var request = CoacheeRequest();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            await _serviceRequestService.SetCoachDecisionAsync(1, decision, Coach());
            var decidedAt = request.CoachDecisionAt;
            await _serviceRequestService.SetCoachDecisionAsync(1, decision, Coach());

            ClassicAssert.AreEqual(decidedAt, request.CoachDecisionAt);
            await _uow.Received(1).SaveChangesAsync(false);
            _asyncRunner.ReceivedWithAnyArgs(1).Run<IServiceRequestNotificationService>(default, default);
        }

        [TestCase("Software", "CoachId")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "AnotherManager")]
        public async Task SetCoachDecisionAsync_CallerIsNotTheRequestersCoach_IsForbidden(string category, string managerId)
        {
            var request = CoacheeRequest(category, managerId);
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await _serviceRequestService.SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Approved, Coach()));
            ClassicAssert.IsNull(request.CoachDecision);
            await _uow.DidNotReceiveWithAnyArgs().SaveChangesAsync(default(bool));
        }

        [TestCase("Done")]
        [TestCase("Cancelled")]
        [TestCase("Purchased")]
        public async Task SetCoachDecisionAsync_RequestIsNoLongerPending_IsRefused(string status)
        {
            var request = CoacheeRequest(status: status);
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _serviceRequestService.SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Approved, Coach()));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestIsClosed, exception.ErrorCode);
            ClassicAssert.IsNull(request.CoachDecision);
        }

        [Test]
        public async Task SetCoachDecisionAsync_RequestInAnotherOrganization_IsNotFound()
        {
            var request = CoacheeRequest();
            request.OrganizationId = 2;
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _serviceRequestService.SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Approved, Coach()));

            ClassicAssert.AreEqual(ErrorCodes.ContentDoesNotExist, exception.ErrorCode);
        }

        [Test]
        public async Task GetIdsNeedingMyApprovalAsync_RequestAborted_StopsTheQuery()
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest() });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _serviceRequestService.GetIdsNeedingMyApprovalAsync(
                    new[] { 1 },
                    new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" },
                    new CancellationToken(true)));
        }

        [Test]
        public async Task GetTeamPendingCountAsync_RequestAborted_StopsTheQuery()
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { CoacheeRequest() });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(Array.Empty<ServiceRequestComment>());

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _serviceRequestService.GetTeamPendingCountAsync(
                    new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" },
                    new CancellationToken(true)));
        }

        [Test]
        public async Task Should_Throw_When_Service_Request_Does_Not_Exist()
        {
            MockServiceRequests();

            var comment = new ServiceRequestCommentDto
            {
                Content = "test content",
                ServiceRequestId = 1
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "UserId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.CreateCommentAsync(comment, userAndOrg));
        }

        [Test]
        public async Task Should_Return_Successfully_Created_Service_Request()
        {
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();

            var serviceRequestDto = new ServiceRequestDto
            {
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle"
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "UserId"
            };

            await _serviceRequestService.CreateNewServiceRequestAsync(serviceRequestDto, userAndOrg);
            _serviceRequestsDbSet.Received(1).Add(Arg.Any<ServiceRequest>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [TestCase(true)]
        [TestCase(false)]
        [TestCase(null)]
        public async Task Should_Create_Kudos_Service_Request_Public_Unless_Hiding_Is_Requested(bool? requested)
        {
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();

            await _serviceRequestService.CreateNewServiceRequestAsync(
                new ServiceRequestDto { PriorityId = 1, ServiceRequestCategoryId = 2, Title = "Sewing machine", IsKudosCommentHidden = requested },
                new UserAndOrganizationDto { OrganizationId = 2, UserId = "UserId" });

            _serviceRequestsDbSet.Received(1).Add(Arg.Is<ServiceRequest>(x => x.IsKudosCommentHidden == (requested == true)));
        }

        [Test]
        public async Task Should_Ignore_Comment_Hiding_On_A_Service_Request_Outside_The_Kudos_Category()
        {
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();

            await _serviceRequestService.CreateNewServiceRequestAsync(
                new ServiceRequestDto { PriorityId = 1, ServiceRequestCategoryId = 1, Title = "Chair", IsKudosCommentHidden = true },
                new UserAndOrganizationDto { OrganizationId = 2, UserId = "UserId" });

            _serviceRequestsDbSet.Received(1).Add(Arg.Is<ServiceRequest>(x => !x.IsKudosCommentHidden));
        }

        [Test]
        public async Task Should_Let_The_Creator_Change_Comment_Hiding()
        {
            await UpdateHiddenKudosRequestAsync("UserId", hidden: false);

            Assert.That((await _serviceRequestsDbSet.FirstAsync(x => x.Id == 4)).IsKudosCommentHidden, Is.False);
        }

        [Test]
        public async Task Should_Keep_Comment_Hiding_When_The_Update_Does_Not_Mention_It()
        {
            await UpdateHiddenKudosRequestAsync("UserId", hidden: null);

            Assert.That((await _serviceRequestsDbSet.FirstAsync(x => x.Id == 4)).IsKudosCommentHidden, Is.True);
        }

        [Test]
        public async Task Should_Not_Let_An_Admin_Change_Comment_Hiding_Of_Someone_Elses_Request()
        {
            await UpdateHiddenKudosRequestAsync("AdminId", hidden: false);

            Assert.That((await _serviceRequestsDbSet.FirstAsync(x => x.Id == 4)).IsKudosCommentHidden, Is.True);
        }

        [Test]
        public async Task Should_Throw_When_Priority_Id_Does_Not_Exist()
        {
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();

            var serviceRequestDto = new ServiceRequestDto
            {
                Description = "testDescription",
                PriorityId = 2,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle"
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "UserId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.CreateNewServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Throw_When_Category_Id_Does_Not_Exist()
        {
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();

            var serviceRequestDto = new ServiceRequestDto
            {
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 21,
                Title = "tetsTitle"
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "UserId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.CreateNewServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Return_Successfully_Updated_Service_Request_As_Admin()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 1,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 1,
                KudosAmmount = 1
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg);

            var updatedServiceRequest = await _serviceRequestsDbSet.FirstAsync(x => x.Id == serviceRequestDto.Id);

            ClassicAssert.AreEqual("test1", updatedServiceRequest.CategoryName);
            ClassicAssert.AreEqual(serviceRequestDto.Title, updatedServiceRequest.Title);
            ClassicAssert.AreEqual(serviceRequestDto.PriorityId, updatedServiceRequest.PriorityId);
            ClassicAssert.AreEqual(serviceRequestDto.KudosAmmount, updatedServiceRequest.KudosAmmount);

            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public async Task Should_Return_Successfully_Updated_Service_Request_As_Request_Creator()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 1,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 2
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "UserId"
            };

            await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg);

            var updatedServiceRequest = await _serviceRequestsDbSet.FirstAsync(x => x.Id == serviceRequestDto.Id);

            ClassicAssert.AreEqual(null, updatedServiceRequest.CategoryName);
            ClassicAssert.AreEqual(null, updatedServiceRequest.Title);
            ClassicAssert.AreEqual(serviceRequestDto.PriorityId, updatedServiceRequest.PriorityId);
            ClassicAssert.AreEqual(null, updatedServiceRequest.KudosAmmount);
            ClassicAssert.AreEqual(1, updatedServiceRequest.StatusId);

            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public async Task Should_Throw_When_Changing_Category_From_Kudos_To_Others()
        {
            // Arrange
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 2,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 2
            };

            // Assert
            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Throw_When_Changing_Category_From_Others_To_Kudos()
        {
            // Arrange
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 1,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 2,
                Title = "tetsTitle",
                StatusId = 2
            };

            // Assert
            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Return_Successfully_Updated_Service_Request_Status()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 1,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 2
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg);

            var updatedServiceRequest = await _serviceRequestsDbSet.FirstAsync(x => x.Id == serviceRequestDto.Id);

            ClassicAssert.AreEqual(serviceRequestDto.StatusId, updatedServiceRequest.StatusId);

            await _uow.Received(1).SaveChangesAsync(false);
        }

        [TestCase("Laptop", "24-inch", 4)]
        [TestCase("Second monitor", "MacBook Pro", 4)]
        [TestCase("Second monitor", "24-inch", 1)]
        public async Task UpdateServiceRequestAsync_CoachApproved_RefusesTheRequestersChanges(string title, string description, int categoryId)
        {
            var request = MockCoacheeRequestForUpdate(ServiceRequestCoachDecision.Approved);

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await UpdateCoacheeRequestAsync("UserId", title, description, categoryId));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestIsApprovedByCoach, exception.ErrorCode);
            ClassicAssert.AreEqual("Second monitor", request.Title);
            ClassicAssert.AreEqual("24-inch", request.Description);
            ClassicAssert.AreEqual(BusinessLayerConstants.AdditionalHardwareServiceCategory, request.CategoryName);
            await _uow.DidNotReceiveWithAnyArgs().SaveChangesAsync(default(bool));
        }

        [TestCase(null, "new.jpg")]
        [TestCase("old.jpg", "new.jpg")]
        [TestCase("old.jpg", null)]
        public async Task UpdateServiceRequestAsync_CoachApproved_RefusesTheRequestersImageChange(string stored, string posted)
        {
            var request = MockCoacheeRequestForUpdate(ServiceRequestCoachDecision.Approved);
            request.PictureId = stored;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await UpdateCoacheeRequestAsync("UserId", "Second monitor", "24-inch", pictureId: posted));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestIsApprovedByCoach, exception.ErrorCode);
            ClassicAssert.AreEqual(stored, request.PictureId);
            await _uow.DidNotReceiveWithAnyArgs().SaveChangesAsync(default(bool));
        }

        [Test]
        public async Task UpdateServiceRequestAsync_CoachApproved_StillSavesTheRequestersPriority()
        {
            var request = MockCoacheeRequestForUpdate(ServiceRequestCoachDecision.Approved);
            request.PictureId = "old.jpg";

            await UpdateCoacheeRequestAsync("UserId", "Second monitor ", "24-inch", pictureId: "old.jpg");

            ClassicAssert.AreEqual(1, request.PriorityId);
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [TestCase("AdminId", "UserId")]
        [TestCase("AdminId", "AdminId")]
        [TestCase("AssigneeId", "UserId")]
        public async Task UpdateServiceRequestAsync_CoachApproved_AdminsAndAssigneesStillEdit(string callerId, string requesterId)
        {
            var request = MockCoacheeRequestForUpdate(ServiceRequestCoachDecision.Approved);
            request.EmployeeId = requesterId;

            await UpdateCoacheeRequestAsync(callerId, "Monitor", "27-inch", 1, "new.jpg");

            ClassicAssert.AreEqual("Monitor", request.Title);
            ClassicAssert.AreEqual("27-inch", request.Description);
            ClassicAssert.AreEqual("test1", request.CategoryName);
            ClassicAssert.AreEqual("new.jpg", request.PictureId);
        }

        [Test]
        public async Task UpdateServiceRequestAsync_CoachApproved_RefusesAnAssigneeEditingTheirOwnRequest()
        {
            var request = MockCoacheeRequestForUpdate(ServiceRequestCoachDecision.Approved);
            request.EmployeeId = "AssigneeId";

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await UpdateCoacheeRequestAsync("AssigneeId", "Second monitor", "24-inch", 1));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestIsApprovedByCoach, exception.ErrorCode);
        }

        [TestCase(null)]
        [TestCase(ServiceRequestCoachDecision.Rejected)]
        public async Task UpdateServiceRequestAsync_CoachHasNotApproved_ChangesTheDescription(ServiceRequestCoachDecision? decision)
        {
            var request = MockCoacheeRequestForUpdate(decision);

            await UpdateCoacheeRequestAsync("UserId", "Second monitor", "27-inch");

            ClassicAssert.AreEqual("27-inch", request.Description);
        }

        [TestCase("AdminId", "Cancelled", 1)]
        [TestCase("AdminId", "Cancelled", 2)]
        [TestCase("AdminId", "Done", 1)]
        [TestCase("AssigneeId", "Cancelled", 1)]
        public async Task UpdateServiceRequestAsync_RejectedRequestIsReopened_ClearsTheCoachDecision(string callerId, string currentStatus, int newStatusId)
        {
            var request = MockDecidedRequestForStatusChange(ServiceRequestCoachDecision.Rejected, currentStatus);
            var notifier = NotifyDirectly();

            await ChangeStatusAsync(callerId, newStatusId);

            ClassicAssert.IsNull(request.CoachDecision);
            ClassicAssert.IsNull(request.CoachDecisionById);
            ClassicAssert.IsNull(request.CoachDecisionAt);
            await notifier.Received(1).NotifyCoachAboutNeededApprovalAsync(1, callerId);
        }

        [TestCase("AdminId", ServiceRequestCoachDecision.Rejected, "Cancelled", 4)]
        [TestCase("AdminId", ServiceRequestCoachDecision.Rejected, "Cancelled", 3)]
        [TestCase("AdminId", ServiceRequestCoachDecision.Rejected, "Open", 2)]
        [TestCase("UserId", ServiceRequestCoachDecision.Rejected, "Cancelled", 1)]
        [TestCase("AdminId", ServiceRequestCoachDecision.Approved, "Cancelled", 1)]
        public async Task UpdateServiceRequestAsync_RejectedRequestIsNotReopened_KeepsTheCoachDecision(string callerId, ServiceRequestCoachDecision decision, string currentStatus, int newStatusId)
        {
            var request = MockDecidedRequestForStatusChange(decision, currentStatus);
            var notifier = NotifyDirectly();

            await ChangeStatusAsync(callerId, newStatusId);

            ClassicAssert.AreEqual(decision, request.CoachDecision);
            ClassicAssert.AreEqual("CoachId", request.CoachDecisionById);
            ClassicAssert.IsNotNull(request.CoachDecisionAt);
            await notifier.DidNotReceiveWithAnyArgs().NotifyCoachAboutNeededApprovalAsync(default, default);
        }

        [TestCase("AdminId", "Open", 1)]
        [TestCase("AdminId", "Open", 2)]
        [TestCase("AdminId", "Cancelled", 1)]
        [TestCase("AssigneeId", "In Progress", 2)]
        public async Task UpdateServiceRequestAsync_MovedIntoAdditionalHardware_AsksTheCoach(string callerId, string currentStatus, int newStatusId)
        {
            MockOfficeRequestForCategoryChange(null, currentStatus);
            var notifier = NotifyDirectly();

            await ChangeStatusAsync(callerId, newStatusId);

            await notifier.Received(1).NotifyCoachAboutNeededApprovalAsync(1, callerId);
        }

        [Test]
        public async Task UpdateServiceRequestAsync_RejectedRequestIsReopenedAndMovedIntoAdditionalHardware_AsksTheCoachOnce()
        {
            MockOfficeRequestForCategoryChange(ServiceRequestCoachDecision.Rejected, "Cancelled");
            var notifier = NotifyDirectly();

            await ChangeStatusAsync("AdminId", 1);

            await notifier.Received(1).NotifyCoachAboutNeededApprovalAsync(1, "AdminId");
        }

        [TestCase("AdminId", null, "Open", 3, 4)]
        [TestCase("AdminId", null, "Open", 4, 4)]
        [TestCase("AdminId", null, "Open", 2, 1)]
        [TestCase("AdminId", ServiceRequestCoachDecision.Approved, "Open", 1, 4)]
        [TestCase("AdminId", ServiceRequestCoachDecision.Rejected, "Open", 1, 4)]
        [TestCase("UserId", null, "Open", 1, 4)]
        public async Task UpdateServiceRequestAsync_CoachHasNothingToDecideAfterTheChange_DoesNotAskTheCoach(string callerId, ServiceRequestCoachDecision? decision, string currentStatus, int newStatusId, int categoryId)
        {
            MockOfficeRequestForCategoryChange(decision, currentStatus);
            var notifier = NotifyDirectly();

            await ChangeStatusAsync(callerId, newStatusId, categoryId: categoryId);

            await notifier.DidNotReceiveWithAnyArgs().NotifyCoachAboutNeededApprovalAsync(default, default);
        }

        [Test]
        public async Task UpdateServiceRequestAsync_UndecidedRequestStaysInAdditionalHardware_DoesNotAskTheCoachAgain()
        {
            MockDecidedRequestForStatusChange(null, "Open");
            var notifier = NotifyDirectly();

            await ChangeStatusAsync("AdminId", 2);

            await notifier.DidNotReceiveWithAnyArgs().NotifyCoachAboutNeededApprovalAsync(default, default);
        }

        [TestCase("AdminId", 1)]
        [TestCase("AdminId", 2)]
        [TestCase("AssigneeId", 1)]
        public async Task UpdateServiceRequestAsync_StatusChangedSinceThePageWasLoaded_IsRefused(string callerId, int newStatusId)
        {
            var request = MockDecidedRequestForStatusChange(ServiceRequestCoachDecision.Rejected, "Cancelled");
            var notifier = NotifyDirectly();

            var exception = await Assert.ThrowsAsync<ValidationException>(async () => await ChangeStatusAsync(callerId, newStatusId, loadedStatusId: 1));

            ClassicAssert.AreEqual(PremiumErrorCodes.ServiceRequestStatusHasChanged, exception.ErrorCode);
            ClassicAssert.AreEqual(4, request.StatusId);
            ClassicAssert.AreEqual(ServiceRequestCoachDecision.Rejected, request.CoachDecision);
            await _uow.DidNotReceiveWithAnyArgs().SaveChangesAsync(default(bool));
            await notifier.DidNotReceiveWithAnyArgs().NotifyCoachAboutNeededApprovalAsync(default, default);
        }

        [TestCase("Cancelled", 4)]
        [TestCase("Done", 3)]
        public async Task UpdateServiceRequestAsync_ReopenedFromAnUpToDatePage_ClearsTheCoachDecision(string currentStatus, int loadedStatusId)
        {
            var request = MockDecidedRequestForStatusChange(ServiceRequestCoachDecision.Rejected, currentStatus);

            await ChangeStatusAsync("AdminId", 1, loadedStatusId);

            ClassicAssert.AreEqual(1, request.StatusId);
            ClassicAssert.IsNull(request.CoachDecision);
        }

        [Test]
        public async Task UpdateServiceRequestAsync_RequestersPageHasAnOldStatus_StillSavesTheirChanges()
        {
            var request = MockDecidedRequestForStatusChange(ServiceRequestCoachDecision.Rejected, "Cancelled");

            await ChangeStatusAsync("UserId", 1, loadedStatusId: 1);

            ClassicAssert.AreEqual(1, request.PriorityId);
            ClassicAssert.AreEqual(4, request.StatusId);
            ClassicAssert.AreEqual(ServiceRequestCoachDecision.Rejected, request.CoachDecision);
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public async Task Should_Throw_When_User_Has_No_Permission_To_Update_Service_Request()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 1,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 2
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AnotherUserId"
            };

            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Throw_When_Editing_Kudos_Finished_Service_Request()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 2,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 1,
                Title = "tetsTitle",
                StatusId = 1
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg));
        }

        [Test]
        public async Task Should_Keep_Historical_Category_When_Its_Type_Was_Deleted()
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 3,
                Description = "testDescription",
                PriorityId = 1,
                ServiceRequestCategoryId = 0,
                Title = "tetsTitle",
                StatusId = 3
            };

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "AdminId"
            };

            await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, userAndOrg);

            var updatedServiceRequest = await _serviceRequestsDbSet.FirstAsync(x => x.Id == serviceRequestDto.Id);
            ClassicAssert.AreEqual("deletedType", updatedServiceRequest.CategoryName);
            ClassicAssert.AreEqual("testDescription", updatedServiceRequest.Description);
        }

        [Test]
        public async Task Should_Throw_When_Deleting_Category_Used_By_Pending_Service_Requests()
        {
            MockServiceRequestCategories();
            MockServiceRequestsForCategoryDeletion();

            await Assert.ThrowsAsync<ValidationException>(async () => await _serviceRequestService.DeleteCategoryAsync(1, "AdminId"));
            _serviceRequestCategoryDbSet.DidNotReceive().Remove(Arg.Any<ServiceRequestCategory>());
        }

        [Test]
        public async Task Should_Delete_Category_When_Only_Closed_Service_Requests_Use_It()
        {
            MockServiceRequestCategories();
            MockServiceRequestsForCategoryDeletion();

            await _serviceRequestService.DeleteCategoryAsync(3, "AdminId");

            _serviceRequestCategoryDbSet.Received(1).Remove(Arg.Is<ServiceRequestCategory>(x => x.Id == 3));
            await _uow.Received(1).SaveChangesAsync("AdminId");
        }

        private void MockRequestsForPendingCount()
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new List<ServiceRequest>
            {
                PendingCountRequest(1, 1, "UserId", "Hardware", "Open"),
                PendingCountRequest(2, 1, "AnotherUserId", "Office", "In Progress"),
                PendingCountRequest(3, 1, "UserId", "Office", "In Progress"),
                PendingCountRequest(4, 1, "AnotherUserId", "Hardware", "Open"),
                PendingCountRequest(5, 1, "UserId", "Hardware", "Done"),
                PendingCountRequest(6, 1, "AnotherUserId", "Office", "Cancelled"),
                PendingCountRequest(7, 2, "UserId", "Office", "Open")
            }.AsQueryable());

            _serviceRequestCategoryDbSet.SetDbSetDataForAsync(new List<ServiceRequestCategory>
            {
                new ServiceRequestCategory { Id = 1, Name = "Hardware", Assignees = new List<ApplicationUser>() },
                new ServiceRequestCategory
                {
                    Id = 2,
                    Name = "Office",
                    Assignees = new List<ApplicationUser> { new ApplicationUser { Id = "AssigneeId" } }
                }
            }.AsQueryable());
        }

        private static ServiceRequest PendingCountRequest(int id, int organizationId, string employeeId, string categoryName, string status)
        {
            return new ServiceRequest
            {
                Id = id,
                OrganizationId = organizationId,
                EmployeeId = employeeId,
                CategoryName = categoryName,
                Employee = new ApplicationUser { Id = employeeId },
                Status = new ServiceRequestStatus { Title = status }
            };
        }

        private void MockServiceRequestsForCategoryDeletion()
        {
            var serviceRequests = new List<ServiceRequest>
            {
                new ServiceRequest
                {
                    Id = 1,
                    OrganizationId = 1,
                    CategoryName = "test1",
                    Status = new ServiceRequestStatus { Title = "In Progress" }
                },
                new ServiceRequest
                {
                    Id = 2,
                    OrganizationId = 1,
                    CategoryName = "test2",
                    Status = new ServiceRequestStatus { Title = "Done" }
                },
                new ServiceRequest
                {
                    Id = 3,
                    OrganizationId = 1,
                    CategoryName = "test2",
                    Status = new ServiceRequestStatus { Title = "Cancelled" }
                }
            }.AsQueryable();

            _serviceRequestsDbSet.SetDbSetDataForAsync(serviceRequests);
        }

        private async Task UpdateHiddenKudosRequestAsync(string userId, bool? hidden)
        {
            MockServiceRequestForUpdate();
            MockServiceRequestCategories();
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            var serviceRequestDto = new ServiceRequestDto
            {
                Id = 4,
                PriorityId = 1,
                ServiceRequestCategoryId = 2,
                Title = "Sewing machine",
                StatusId = 1,
                IsKudosCommentHidden = hidden
            };

            await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, new UserAndOrganizationDto { OrganizationId = 1, UserId = userId });
        }

        private void MockPermissioService()
        {
            _permissionService
                .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "AdminId" && x.OrganizationId == 1), AdministrationPermissions.ServiceRequest)
                .Returns(true);

            _permissionService
                .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "UserId" && x.OrganizationId == 1), AdministrationPermissions.ServiceRequest)
                .Returns(false);

            _permissionService
               .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "AnotherUserId" && x.OrganizationId == 1), AdministrationPermissions.ServiceRequest)
               .Returns(false);
        }

        private void MockServiceRequestForUpdate()
        {
            var serviceRequests = new List<ServiceRequest>
            {
                new ServiceRequest
                {
                    Id = 1,
                    OrganizationId = 1,
                    Status = new ServiceRequestStatus
                    {
                        Title = "Open"
                    },
                    StatusId = 1,
                    EmployeeId = "UserId"
                },
                new ServiceRequest
                {
                    Id = 2,
                    OrganizationId = 1,
                    Status = new ServiceRequestStatus
                    {
                        Title = "Done"
                    },
                    CategoryName = "Kudos",
                    StatusId = 1,
                    EmployeeId = "UserId"
                },
                new ServiceRequest
                {
                    Id = 3,
                    OrganizationId = 1,
                    Status = new ServiceRequestStatus
                    {
                        Title = "Done"
                    },

                    // Its type was deleted after the request was closed, so no live
                    // category maps back to this name.
                    CategoryName = "deletedType",
                    StatusId = 3,
                    EmployeeId = "UserId"
                },
                new ServiceRequest
                {
                    Id = 4,
                    OrganizationId = 1,
                    Status = new ServiceRequestStatus
                    {
                        Title = "Open"
                    },
                    CategoryName = "Kudos",
                    StatusId = 1,
                    EmployeeId = "UserId",
                    IsKudosCommentHidden = true
                }
            }.AsQueryable();

            _serviceRequestsDbSet.SetDbSetDataForAsync(serviceRequests);
        }

        private void MockServiceRequests()
        {
            var serviceRequests = new List<ServiceRequest>
            {
                new ServiceRequest
                {
                    Id = 1,
                    OrganizationId = 1,
                    EmployeeId = "UserId",
                    CategoryName = "test1"
                }
            }.AsQueryable();

            _serviceRequestsDbSet.SetDbSetDataForAsync(serviceRequests);
        }

        private void MockRequestWithCoach(string category, string managerId)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new List<ServiceRequest>
            {
                new ServiceRequest
                {
                    Id = 1,
                    OrganizationId = 1,
                    EmployeeId = "UserId",
                    Employee = new ApplicationUser { Id = "UserId", ManagerId = managerId },
                    CategoryName = category
                }
            }.AsQueryable());
            MockCategoriesWithAdditionalHardware();
        }

        private static ServiceRequest CoacheeRequest(
            string category = BusinessLayerConstants.AdditionalHardwareServiceCategory,
            string managerId = "CoachId",
            string status = "Open",
            bool requesterIsDeleted = false)
        {
            return new ServiceRequest
            {
                Id = 1,
                OrganizationId = 1,
                EmployeeId = "UserId",
                Employee = new ApplicationUser { Id = "UserId", ManagerId = managerId, IsDeleted = requesterIsDeleted },
                CategoryName = category,
                Status = new ServiceRequestStatus { Title = status }
            };
        }

        private ServiceRequest MockCoacheeRequestForUpdate(ServiceRequestCoachDecision? decision)
        {
            var request = CoacheeRequest();
            request.Title = "Second monitor";
            request.Description = "24-inch";
            request.StatusId = 1;
            request.CoachDecision = decision;
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            MockCategoriesWithAdditionalHardware().Assignees.Add(new ApplicationUser { Id = "AssigneeId" });
            MockServiceRequestPriorities();
            MockServiceRequestStatuses();
            MockPermissioService();

            return request;
        }

        private async Task UpdateCoacheeRequestAsync(string userId, string title, string description, int categoryId = 4, string pictureId = null)
        {
            await _serviceRequestService.UpdateServiceRequestAsync(
                new ServiceRequestDto { Id = 1, Title = title, Description = description, PriorityId = 1, StatusId = 2, ServiceRequestCategoryId = categoryId, PictureId = pictureId },
                new UserAndOrganizationDto { OrganizationId = 1, UserId = userId });
        }

        private ServiceRequest MockDecidedRequestForStatusChange(ServiceRequestCoachDecision? decision, string currentStatus)
        {
            var request = MockCoacheeRequestForUpdate(decision);
            var statuses = new[]
            {
                new ServiceRequestStatus { Id = 1, Title = "Open" },
                new ServiceRequestStatus { Id = 2, Title = "In Progress" },
                new ServiceRequestStatus { Id = 3, Title = "Done" },
                new ServiceRequestStatus { Id = 4, Title = "Cancelled" }
            };
            _serviceRequestStatusDbSet.SetDbSetDataForAsync(statuses);
            request.Status = statuses.Single(x => x.Title == currentStatus);
            request.StatusId = request.Status.Id;
            request.CoachDecisionById = "CoachId";
            request.CoachDecisionAt = DateTime.UtcNow;

            return request;
        }

        private void MockOfficeRequestForCategoryChange(ServiceRequestCoachDecision? decision, string currentStatus)
        {
            MockDecidedRequestForStatusChange(decision, currentStatus).CategoryName = "test2";
            _serviceRequestCategoryDbSet.Single(x => x.Name == "test2").Assignees = new List<ApplicationUser> { new ApplicationUser { Id = "AssigneeId" } };
        }

        private async Task ChangeStatusAsync(string userId, int statusId, int? loadedStatusId = null, int categoryId = 4)
        {
            await _serviceRequestService.UpdateServiceRequestAsync(
                new ServiceRequestDto { Id = 1, Title = "Second monitor", Description = "24-inch", PriorityId = 1, StatusId = statusId, LoadedStatusId = loadedStatusId, ServiceRequestCategoryId = categoryId },
                new UserAndOrganizationDto { OrganizationId = 1, UserId = userId });
        }

        private static UserAndOrganizationDto Coach()
        {
            return new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" };
        }

        private Func<Func<IServiceRequestNotificationService, Task>> CaptureNotification()
        {
            Func<IServiceRequestNotificationService, Task> captured = null;
            _asyncRunner
                .When(runner => runner.Run(Arg.Any<Func<IServiceRequestNotificationService, Task>>(), Arg.Any<string>()))
                .Do(call => captured = call.Arg<Func<IServiceRequestNotificationService, Task>>());

            return () => captured;
        }

        private IServiceRequestNotificationService NotifyDirectly()
        {
            var notifier = Substitute.For<IServiceRequestNotificationService>();
            _asyncRunner
                .When(runner => runner.Run(Arg.Any<Func<IServiceRequestNotificationService, Task>>(), Arg.Any<string>()))
                .Do(call => call.Arg<Func<IServiceRequestNotificationService, Task>>()(notifier));

            return notifier;
        }

        private async Task<int[]> IdsNeedingApprovalOfAsync(string callerId, params int[] requestIds)
        {
            return await _serviceRequestService.GetIdsNeedingMyApprovalAsync(requestIds, new UserAndOrganizationDto { OrganizationId = 1, UserId = callerId });
        }

        private async Task<int> PendingCountForCoachAsync(ServiceRequest request)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            MockCategoriesWithAdditionalHardware();

            return await _serviceRequestService.GetPendingCountAsync(Coach());
        }

        private async Task<int> TeamPendingCountForCoachAsync(ServiceRequest request, params ServiceRequestComment[] comments)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(new[] { request });
            _serviceRequestCommentsDbSet.SetDbSetDataForAsync(comments);

            return await _serviceRequestService.GetTeamPendingCountAsync(new UserAndOrganizationDto { OrganizationId = 1, UserId = "CoachId" });
        }

        private ServiceRequestCategory MockCategoriesWithAdditionalHardware()
        {
            var additionalHardware = new ServiceRequestCategory
            {
                Id = 4,
                Name = BusinessLayerConstants.AdditionalHardwareServiceCategory,
                Assignees = new List<ApplicationUser>()
            };

            _serviceRequestCategoryDbSet.SetDbSetDataForAsync(new List<ServiceRequestCategory>
            {
                new ServiceRequestCategory { Id = 1, Name = "test1", Assignees = new List<ApplicationUser>() },
                new ServiceRequestCategory { Id = 2, Name = "Kudos", Assignees = new List<ApplicationUser>() },
                new ServiceRequestCategory { Id = 3, Name = "test2", Assignees = new List<ApplicationUser>() },
                additionalHardware
            }.AsQueryable());

            return additionalHardware;
        }

        private void MockCategoryWithAssignee()
        {
            var serviceRequestCategories = new List<ServiceRequestCategory>
            {
                new ServiceRequestCategory
                {
                    Id = 1,
                    Name = "test1",
                    Assignees = new List<ApplicationUser> { new ApplicationUser { Id = "AssigneeId" } }
                }
            }.AsQueryable();

            _serviceRequestCategoryDbSet.SetDbSetDataForAsync(serviceRequestCategories);
        }

        private void MockServiceRequestCategories()
        {
            var serviceRequestCategories = new List<ServiceRequestCategory>
            {
                new ServiceRequestCategory
                {
                    Id = 1,
                    Name = "test1"
                },
                new ServiceRequestCategory
                {
                    Id = 2,
                    Name = "Kudos"
                },
                new ServiceRequestCategory
                {
                    Id = 3,
                    Name = "test2"
                }
            }.AsQueryable();

            _serviceRequestCategoryDbSet.SetDbSetDataForAsync(serviceRequestCategories);
        }

        private void MockServiceRequestPriorities()
        {
            var serviceRequestPrarioty = new List<ServiceRequestPriority>
            {
                new ServiceRequestPriority
                {
                    Id = 1,
                    Title = "test1"
                }
            }.AsQueryable();

            _serviceRequestPriorityDbSet.SetDbSetDataForAsync(serviceRequestPrarioty);
        }

        private void MockServiceRequestStatuses()
        {
            var serviceRequestStatuses = new List<ServiceRequestStatus>
            {
                new ServiceRequestStatus
                {
                    Id = 1,
                    Title = "Open"
                },
                new ServiceRequestStatus
                {
                    Id = 2,
                    Title = "InProgress"
                },
                new ServiceRequestStatus
                {
                    Id = 3,
                    Title = "Done"
                }
            }.AsQueryable();

            _serviceRequestStatusDbSet.SetDbSetDataForAsync(serviceRequestStatuses);
        }
    }
}