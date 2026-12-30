using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MapsterMapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Domain.Services.KudosShop;
using Shrooms.Premium.Domain.Services.ServiceRequests;
using Shrooms.Premium.Presentation.Api.Controllers;
using Shrooms.Premium.Presentation.WebViewModels.ServiceRequests;
using Shrooms.Premium.Tests.Mocks;
using Shrooms.Premium.Tests.ModelMappings;
using Shrooms.Presentation.Api.Helpers;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.Controllers.WebApi
{
    [TestFixture]
    public class ServiceRequestsControllerTests
    {
        private ServiceRequestsController _sut;

        private const string CurrentUserId = "1";

        private IPermissionService _permissionService;
        private IServiceRequestService _serviceRequestService;
        private IRepository<ServiceRequest> _serviceRequestRepository;
        private List<ServiceRequest> _requests;

        // The include list the controller handed the repository last.
        private string _loadedIncludes;

        [SetUp]
        public void TestInitializers()
        {
            _loadedIncludes = null;

            var unitOfWork = Substitute.For<IUnitOfWork>();
            _serviceRequestRepository = Substitute.For<IRepository<ServiceRequest>>();
            unitOfWork.GetRepository<ServiceRequest>().Returns(_serviceRequestRepository);

            _permissionService = Substitute.For<IPermissionService>();
            _permissionService
                .UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(true);

            _serviceRequestService = Substitute.For<IServiceRequestService>();
            _serviceRequestService.GetCategoriesAsync(Arg.Any<CancellationToken>()).Returns(new List<ServiceRequestCategoryDto>());

            _requests = new List<ServiceRequest>
            {
                Request(1, "Broken laptop screen", "Ann", "Smith"),
                Request(2, "New keyboard", "Bob", "Jones"),
            };

            // The repository normally hands the filter to the database; here it
            // is applied in memory so the expression itself is what's tested.
            // Note: in memory string.Contains is ordinal, so matching is
            // case-sensitive here while production runs a case-insensitive
            // collation. Expectations below use the seeded casing on purpose.
            _serviceRequestRepository
                .Get(
                    Arg.Any<Expression<Func<ServiceRequest, bool>>>(),
                    Arg.Any<int>(),
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<int?>())
                .Returns(call =>
                {
                    _loadedIncludes = call.ArgAt<string>(3);
                    var filter = call.Arg<Expression<Func<ServiceRequest, bool>>>();
                    return new TestDbAsyncEnumerable<ServiceRequest>(_requests.Where(filter.Compile()));
                });

            var comments = new List<ServiceRequestComment>
            {
                new ServiceRequestComment { Id = 10, ServiceRequestId = 1, Content = "On it", Employee = new ApplicationUser { FirstName = "Bob" } }
            };
            var commentRepository = Substitute.For<IRepository<ServiceRequestComment>>();
            unitOfWork.GetRepository<ServiceRequestComment>().Returns(commentRepository);
            commentRepository
                .Get(
                    Arg.Any<Expression<Func<ServiceRequestComment, bool>>>(),
                    Arg.Any<int>(),
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<int?>())
                .Returns(call =>
                {
                    var filter = call.Arg<Expression<Func<ServiceRequestComment, bool>>>();
                    return new TestDbAsyncEnumerable<ServiceRequestComment>(comments.Where(filter.Compile()));
                });

            _sut = new ServiceRequestsController(
                ModelMapper.Create(),
                unitOfWork,
                Substitute.For<IKudosShopService>(),
                _permissionService,
                _serviceRequestService,
                Substitute.For<IServiceRequestExportService>());
            _sut.SetUpControllerForTesting();
        }

        // The reported bug: first and last name live in separate columns, so
        // looking for the whole phrase in either one matched nothing.
        [Test]
        public async Task GetPagedFiltered_SearchSpansFirstAndLastName_ReturnsRequest()
        {
            var titles = await SearchTitlesAsync("Ann Smith");

            ClassicAssert.AreEqual(new[] { "Broken laptop screen" }, titles);
        }

        [Test]
        public async Task GetPagedFiltered_SearchIsOneName_ReturnsRequest()
        {
            var titles = await SearchTitlesAsync("Smith");

            ClassicAssert.AreEqual(new[] { "Broken laptop screen" }, titles);
        }

        // Words are matched one by one, so they need not sit next to each other
        // in the title the way a single substring match demanded.
        [Test]
        public async Task GetPagedFiltered_SearchWordsAreNotAdjacentInTitle_ReturnsRequest()
        {
            var titles = await SearchTitlesAsync("screen Broken");

            ClassicAssert.AreEqual(new[] { "Broken laptop screen" }, titles);
        }

        [Test]
        public async Task GetPagedFiltered_SearchMixesTitleAndName_ReturnsRequest()
        {
            var titles = await SearchTitlesAsync("keyboard Jones");

            ClassicAssert.AreEqual(new[] { "New keyboard" }, titles);
        }

        // Every word has to match something, otherwise a surname belonging to
        // someone else would widen the result set instead of narrowing it.
        [Test]
        public async Task GetPagedFiltered_OneWordMatchesNothing_ReturnsNothing()
        {
            var titles = await SearchTitlesAsync("Ann Jones");

            ClassicAssert.IsEmpty(titles);
        }

        [Test]
        public async Task GetPagedFiltered_SearchIsEmpty_ReturnsEverything()
        {
            var titles = await SearchTitlesAsync(string.Empty);

            ClassicAssert.AreEqual(2, titles.Count);
        }

        // The input arrives straight from the search box, so a stray space left
        // behind while typing must not be treated as a word.
        [Test]
        public async Task GetPagedFiltered_SearchHasTrailingSpace_ReturnsRequest()
        {
            var titles = await SearchTitlesAsync("Ann ");

            ClassicAssert.AreEqual(new[] { "Broken laptop screen" }, titles);
        }
        // Each word costs a SQL parameter and a CHARINDEX call per column, so
        // anything past the cap is dropped rather than queried.
        [Test]
        public async Task GetPagedFiltered_SearchExceedsWordCap_IgnoresTheExtraWords()
        {
            var search = string.Join(" ", Enumerable.Repeat("Ann", WebApiConstants.MaxSearchWords)) + " nonsense";

            var titles = await SearchTitlesAsync(search);

            ClassicAssert.AreEqual(new[] { "Broken laptop screen" }, titles);
        }

        // Everything above runs as an administrator. The rest cover
        // filterForCurrentUser, the branch an ordinary employee hits.

        [Test]
        public async Task GetPagedFiltered_RegularUserSearchesOwnRequestByTitle_ReturnsRequest()
        {
            SeedRequestsOwnedByCurrentUser();
            SignInAsRegularUser();

            var titles = await SearchTitlesAsync("keyboard");

            ClassicAssert.AreEqual(new[] { "New keyboard" }, titles);
        }

        // That clause is already scoped to the viewer's own requests, so matching
        // their own name there would return everything they ever filed.
        [Test]
        public async Task GetPagedFiltered_RegularUserSearchesOwnName_ReturnsNothing()
        {
            SeedRequestsOwnedByCurrentUser();
            SignInAsRegularUser();

            var titles = await SearchTitlesAsync("Smith");

            ClassicAssert.IsEmpty(titles);
        }

        [Test]
        public async Task GetPagedFiltered_RegularUserSearchesSomeoneElsesRequest_ReturnsNothing()
        {
            SignInAsRegularUser();

            var titles = await SearchTitlesAsync("keyboard");

            ClassicAssert.IsEmpty(titles);
        }

        // An assignee does see other people's requests, and there the name
        // columns are what makes the requester searchable.
        [Test]
        public async Task GetPagedFiltered_AssigneeSearchesRequesterName_ReturnsRequest()
        {
            SignInAsRegularUser("Other");

            var titles = await SearchTitlesAsync("Bob Jones");

            ClassicAssert.AreEqual(new[] { "New keyboard" }, titles);
        }

        [Test]
        public async Task GetPagedFiltered_AssigneeSearchesOutsideTheirCategories_ReturnsNothing()
        {
            SignInAsRegularUser("Hardware");

            var titles = await SearchTitlesAsync("Bob Jones");

            ClassicAssert.IsEmpty(titles);
        }

        [Test]
        public async Task GetPagedFiltered_CoachSearchesRequesterName_ReturnsTheirReportsRequestNotCloseable()
        {
            SignInAs(Caller.Coach);

            var request = (await _sut.GetPagedFiltered(search: "Ann Smith")).PagedList.Single();

            ClassicAssert.AreEqual("Broken laptop screen", request.Title);
            ClassicAssert.IsFalse(request.IsCloseable);
        }

        [TestCase(Caller.CoachOfAnotherCategory)]
        [TestCase(Caller.NotTheCoach)]
        public async Task GetPagedFiltered_CallerIsNotACoachOfTheRequest_ReturnsNothing(Caller caller)
        {
            SignInAs(caller);

            ClassicAssert.IsEmpty(await SearchTitlesAsync(string.Empty));
        }

        [Test]
        public async Task TeamPendingCount_ReturnsTheCallersCountAsCount()
        {
            using var source = new CancellationTokenSource();
            _serviceRequestService
                .GetTeamPendingCountAsync(Arg.Is<UserAndOrganizationDto>(u => u.UserId == CurrentUserId), source.Token)
                .Returns(2);

            var json = ToApiJson(((OkObjectResult)await _sut.TeamPendingCount(source.Token)).Value);

            ClassicAssert.AreEqual(new JObject { ["count"] = 2 }.ToString(), json.ToString());
        }

        [TestCase(new[] { 1 }, true)]
        [TestCase(new int[0], false)]
        public async Task Get_NeedsMyApproval_IsWhatTheServiceSays(int[] idsNeedingApproval, bool needsMyApproval)
        {
            SignInAs(Caller.Coach);
            _serviceRequestService
                .GetIdsNeedingMyApprovalAsync(
                    Arg.Is<IEnumerable<int>>(ids => ids.SequenceEqual(new[] { 1 })),
                    Arg.Is<UserAndOrganizationDto>(u => u.UserId == CurrentUserId),
                    Arg.Any<CancellationToken>())
                .Returns(idsNeedingApproval);

            var json = ToApiJson(((OkObjectResult)await _sut.Get(1)).Value);

            ClassicAssert.AreEqual(needsMyApproval, (bool)json["needsMyApproval"]);
        }

        [Test]
        public async Task GetPagedFiltered_NeedsMyApproval_MarksTheRowsTheServiceReturnsInOneCall()
        {
            _serviceRequestService
                .GetIdsNeedingMyApprovalAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new[] { 2 });

            var rows = (await _sut.GetPagedFiltered()).PagedList.ToList();

            ClassicAssert.AreEqual(new[] { false, true }, rows.OrderBy(row => row.Id).Select(row => row.NeedsMyApproval).ToArray());
            await _serviceRequestService.Received(1)
                .GetIdsNeedingMyApprovalAsync(Arg.Is<IEnumerable<int>>(ids => ids.OrderBy(id => id).SequenceEqual(new[] { 1, 2 })), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Get_CoachHasDecided_ResponseCarriesTheDecisionWhoAndWhenInUtc()
        {
            _requests[0].CoachDecision = ServiceRequestCoachDecision.Rejected;
            _requests[0].CoachDecisionBy = new ApplicationUser { FirstName = "Rasa", LastName = "Petraitiene" };
            _requests[0].CoachDecisionAt = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Unspecified);

            var json = JsonConvert.SerializeObject(((OkObjectResult)await _sut.Get(1)).Value, ApiJsonSettings.Create());

            StringAssert.Contains("\"coachDecision\":\"Rejected\"", json);
            StringAssert.Contains("\"coachDecisionBy\":\"Rasa Petraitiene\"", json);
            StringAssert.Contains("\"coachDecisionAt\":\"2026-12-17T09:30:00Z\"", json);
        }

        [Test]
        public async Task GetPagedFiltered_NobodyHasDecided_RowsCarryNullDecisions()
        {
            var row = ToApiJson(await _sut.GetPagedFiltered())["pagedList"].First();

            ClassicAssert.AreEqual(JTokenType.Null, row["coachDecision"].Type);
            ClassicAssert.AreEqual(JTokenType.Null, row["coachDecisionBy"].Type);
            ClassicAssert.AreEqual(JTokenType.Null, row["coachDecisionAt"].Type);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Get_CanDecideAsCoach_IsWhatTheServiceSays(bool canDecide)
        {
            using var source = new CancellationTokenSource();
            _serviceRequestService
                .CanDecideAsCoachAsync(1, Arg.Is<UserAndOrganizationDto>(u => u.UserId == CurrentUserId), source.Token)
                .Returns(canDecide);

            var json = ToApiJson(((OkObjectResult)await _sut.Get(1, cancellationToken: source.Token)).Value);

            ClassicAssert.AreEqual(canDecide, (bool)json["canDecideAsCoach"]);
        }

        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Open", null, "coach", true)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "In Progress", null, "coach", true)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Open", ServiceRequestCoachDecision.Approved, "coach", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Open", ServiceRequestCoachDecision.Rejected, "coach", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Done", null, "coach", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Cancelled", null, "coach", false)]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "Open", null, null, false)]
        [TestCase("Other", "Open", null, "coach", false)]
        public async Task GetPagedFiltered_AwaitingCoachDecision_FollowsCategoryStatusDecisionAndCoach(string category, string status, ServiceRequestCoachDecision? decision, string managerId, bool awaiting)
        {
            _requests[0].CategoryName = category;
            _requests[0].Status.Title = status;
            _requests[0].CoachDecision = decision;
            _requests[0].Employee.ManagerId = managerId;
            _requests[0].Employee.Manager = managerId == null ? null : new ApplicationUser { Id = managerId };

            var rows = ToApiJson(await _sut.GetPagedFiltered())["pagedList"];

            ClassicAssert.AreEqual(new[] { awaiting, false }, rows.OrderBy(row => (int)row["id"]).Select(row => (bool)row["awaitingCoachDecision"]).ToArray());
        }

        [TestCase(Caller.Admin)]
        [TestCase(Caller.Owner)]
        [TestCase(Caller.Coach)]
        public async Task Get_PendingUndecidedAdditionalHardware_EveryViewerSeesItAwaitingTheCoach(Caller caller)
        {
            _requests[0].CategoryName = BusinessLayerConstants.AdditionalHardwareServiceCategory;
            _requests[0].Employee.ManagerId = "coach";
            _requests[0].Employee.Manager = new ApplicationUser { Id = "coach" };
            SignInAs(caller);

            var json = ToApiJson(((OkObjectResult)await _sut.Get(1)).Value);

            ClassicAssert.IsTrue((bool)json["awaitingCoachDecision"]);
        }

        [Test]
        public async Task GetPagedFiltered_RequestersCoachIsDeleted_IsNotAwaitingTheCoach()
        {
            _requests[0].CategoryName = BusinessLayerConstants.AdditionalHardwareServiceCategory;
            _requests[0].Employee.ManagerId = "deleted-coach";
            _requests[0].Employee.Manager = null;

            var row = ToApiJson(await _sut.GetPagedFiltered())["pagedList"].Single(r => (int)r["id"] == 1);

            ClassicAssert.IsFalse((bool)row["awaitingCoachDecision"]);
        }

        [Test]
        public async Task CoachDecision_CallerMaySeeTheRequest_HandsTheDecisionToTheService()
        {
            SignInAs(Caller.Coach);

            var result = await _sut.CoachDecision(new ServiceRequestCoachDecisionViewModel { ServiceRequestId = 1, Decision = ServiceRequestCoachDecision.Approved });

            ClassicAssert.IsInstanceOf<OkResult>(result);
            await _serviceRequestService.Received(1).SetCoachDecisionAsync(1, ServiceRequestCoachDecision.Approved, Arg.Is<UserAndOrganizationDto>(u => u.UserId == CurrentUserId));
        }

        [TestCase(Caller.Stranger, 1)]
        [TestCase(Caller.CoachOfAnotherCategory, 1)]
        [TestCase(Caller.NotTheCoach, 1)]
        [TestCase(Caller.Admin, 99)]
        public async Task CoachDecision_CallerMayNotSeeTheRequest_AnswersNotFound(Caller caller, int requestId)
        {
            SignInAs(caller);

            var result = await _sut.CoachDecision(new ServiceRequestCoachDecisionViewModel { ServiceRequestId = requestId, Decision = ServiceRequestCoachDecision.Approved });

            ClassicAssert.IsInstanceOf<NotFoundResult>(result);
            await _serviceRequestService.DidNotReceiveWithAnyArgs().SetCoachDecisionAsync(default, default, default);
        }

        [TestCase(Caller.Admin)]
        [TestCase(Caller.Assignee)]
        [TestCase(Caller.Owner)]
        public async Task CoachDecision_CallerSeesTheRequestButIsNotTheCoach_AnswersForbidden(Caller caller)
        {
            SignInAs(caller);
            _serviceRequestService
                .SetCoachDecisionAsync(Arg.Any<int>(), Arg.Any<ServiceRequestCoachDecision>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Task.FromException(new UnauthorizedAccessException()));

            var result = await _sut.CoachDecision(new ServiceRequestCoachDecisionViewModel { ServiceRequestId = 1, Decision = ServiceRequestCoachDecision.Approved });

            ClassicAssert.AreEqual(403, ((StatusCodeResult)result).StatusCode);
        }

        [Test]
        public async Task CoachDecision_RequestIsNoLongerPending_AnswersBadRequest()
        {
            SignInAs(Caller.Coach);
            _serviceRequestService
                .SetCoachDecisionAsync(Arg.Any<int>(), Arg.Any<ServiceRequestCoachDecision>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Task.FromException(new ValidationException(PremiumErrorCodes.ServiceRequestIsClosed, "Service request is no longer pending")));

            var result = await _sut.CoachDecision(new ServiceRequestCoachDecisionViewModel { ServiceRequestId = 1, Decision = ServiceRequestCoachDecision.Approved });

            ClassicAssert.IsInstanceOf<BadRequestObjectResult>(result);
        }

        [TestCase("\"Approved\"", ServiceRequestCoachDecision.Approved)]
        [TestCase("\"Rejected\"", ServiceRequestCoachDecision.Rejected)]
        public void CoachDecisionBody_ContractValues_Deserialize(string decision, ServiceRequestCoachDecision expected)
        {
            var body = JsonConvert.DeserializeObject<ServiceRequestCoachDecisionViewModel>(
                $"{{ \"serviceRequestId\": 5, \"decision\": {decision} }}",
                ApiJsonSettings.Create());

            ClassicAssert.AreEqual(5, body.ServiceRequestId);
            ClassicAssert.AreEqual(expected, body.Decision);
        }

        [TestCase("{ \"serviceRequestId\": 5 }")]
        [TestCase("{ \"serviceRequestId\": 5, \"decision\": null }")]
        public void CoachDecisionBody_WithoutDecision_FailsValidation(string json)
        {
            var body = JsonConvert.DeserializeObject<ServiceRequestCoachDecisionViewModel>(json, ApiJsonSettings.Create());

            ClassicAssert.IsFalse(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                body, new System.ComponentModel.DataAnnotations.ValidationContext(body), null, true));
        }

        [Test]
        public void CoachDecisionBody_UndefinedDecision_FailsValidation()
        {
            var body = new ServiceRequestCoachDecisionViewModel { ServiceRequestId = 5, Decision = (ServiceRequestCoachDecision)5 };

            ClassicAssert.IsFalse(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                body, new System.ComponentModel.DataAnnotations.ValidationContext(body), null, true));
        }

        // The responses below are serialized with the API's own settings, so they
        // hold what a client gets. The requester used to be the ApplicationUser
        // entity itself, which put every requester's password hash and security
        // stamp in the list.

        [Test]
        public async Task Get_RequesterHasIdentityData_ResponseCarriesOnlyDisplayFields()
        {
            _requests = new List<ServiceRequest> { RequestWithFullyLoadedRelations() };

            var result = (OkObjectResult)await _sut.Get(1, "Employee, KudosShopItem");
            var json = ToApiJson(result.Value);

            AssertNoIdentityFields(json);
            AssertDisplayOnlyRequester(json["employee"]);
            AssertShopItemWithoutOrganization(json["kudosShopItem"]);
        }

        [Test]
        public async Task GetPagedFiltered_RequesterHasIdentityData_ResponseCarriesOnlyDisplayFields()
        {
            _requests = new List<ServiceRequest> { RequestWithFullyLoadedRelations() };

            var page = await _sut.GetPagedFiltered("Employee, KudosShopItem");
            var json = ToApiJson(page);

            AssertNoIdentityFields(json);
            var request = json["pagedList"].Single();
            AssertDisplayOnlyRequester(request["employee"]);
            AssertShopItemWithoutOrganization(request["kudosShopItem"]);
        }

        // The list shows "Deleted employee" when the requester is gone.
        [Test]
        public async Task GetPagedFiltered_RequesterIsMissing_EmployeeIsNull()
        {
            var request = RequestWithFullyLoadedRelations();
            request.Employee = null;
            _requests = new List<ServiceRequest> { request };

            var json = ToApiJson(await _sut.GetPagedFiltered("Employee"));

            ClassicAssert.AreEqual(JTokenType.Null, json["pagedList"].Single()["employee"].Type);
        }

        // The client chooses which navigations are loaded (includeProperties), so
        // any Identity type reachable from the response type can end up in the
        // JSON, whether or not a test happens to fill it.
        [Test]
        public void ServiceRequestViewModel_ReachesNoIdentityType()
        {
            var identityTypes = ReachableTypes(typeof(ServiceRequestViewModel)).Where(IsIdentityType).ToList();

            ClassicAssert.IsEmpty(identityTypes, string.Join(", ", identityTypes.Select(t => t.Name)));
        }

        // The walk above must see users behind any member shape a view model can have.
        [TestCase(typeof(ArrayOfUsers))]
        [TestCase(typeof(ListOfUsers))]
        [TestCase(typeof(NestedUser))]
        public void ReachableTypes_UserBehindMember_IsFound(Type probe)
        {
            CollectionAssert.Contains(ReachableTypes(probe), typeof(ApplicationUser));
        }

        // The include list is the client's, and the repository loads any path on
        // the entity. Only what the response shows may be loaded; a nested user
        // graph would pull a manager's whole team or everyone in a room.
        [TestCase("Priority, Status, Employee, KudosShopItem", "Priority, Status, Employee, KudosShopItem, Employee.Manager, CoachDecisionBy")]
        [TestCase("Employee.Manager.ManagedUsers, Employee.JobPosition.Users, Employee.Room.ApplicationUsers", "Status, Employee, Employee.Manager, CoachDecisionBy")]
        [TestCase("Employee, Employee.Organization, KudosShopItem.Organization", "Employee, Status, Employee.Manager, CoachDecisionBy")]
        [TestCase(null, "Status, Employee, Employee.Manager, CoachDecisionBy")]
        public async Task GetPagedFiltered_ClientChoosesIncludes_LoadsOnlyWhatTheResponseShows(string requested, string loaded)
        {
            await _sut.GetPagedFiltered(requested);

            ClassicAssert.AreEqual(loaded, _loadedIncludes);
        }

        // What the edit page asks for. ServiceRequestCategory is not a navigation
        // on the entity, so the repository dropped it before this list existed too.
        [Test]
        public async Task Get_FrontendIncludes_LoadsTheResponseNavigations()
        {
            await _sut.Get(1, "Priority, Status, Employee, ServiceRequestCategory, Employee.Manager.ManagedUsers");

            ClassicAssert.AreEqual("Priority, Status, Employee, Employee.Manager, CoachDecisionBy", _loadedIncludes);
        }

        // Opening a request by id follows the list's rule: admins see every request,
        // anyone else their own, those in categories they are assigned to and their
        // reports' Additional Hardware requests. The edit page relies on IsCloseable
        // to let an assignee in and change the status.
        [TestCase(Caller.Owner, false)]
        [TestCase(Caller.Assignee, true)]
        [TestCase(Caller.Admin, false)]
        [TestCase(Caller.Coach, false)]
        public async Task Get_CallerMaySeeTheRequest_ReturnsItWithIsCloseable(Caller caller, bool isCloseable)
        {
            SignInAs(caller);

            var request = (ServiceRequestViewModel)((OkObjectResult)await _sut.Get(1)).Value;

            ClassicAssert.AreEqual(1, request.Id);
            ClassicAssert.AreEqual(isCloseable, request.IsCloseable);
        }

        // Same answer as a request that does not exist, so ids reveal nothing.
        [TestCase(Caller.Stranger)]
        [TestCase(Caller.CoachOfAnotherCategory)]
        [TestCase(Caller.NotTheCoach)]
        public async Task Get_CallerMayNotSeeTheRequest_AnswersNotFound(Caller caller)
        {
            SignInAs(caller);

            ClassicAssert.IsInstanceOf<NotFoundResult>(await _sut.Get(1));
        }

        // The edit page shows its not-found page on 404.
        [Test]
        public async Task Get_RequestDoesNotExist_AnswersNotFound()
        {
            ClassicAssert.IsInstanceOf<NotFoundResult>(await _sut.Get(99));
        }

        [TestCase(Caller.Owner)]
        [TestCase(Caller.Assignee)]
        [TestCase(Caller.Admin)]
        [TestCase(Caller.Coach)]
        public async Task GetComments_CallerMaySeeTheRequest_ReturnsComments(Caller caller)
        {
            SignInAs(caller);

            var comments = (await _sut.GetComments(1)).ToList();

            ClassicAssert.AreEqual(new[] { "On it" }, comments.Select(c => c.Content).ToArray());
        }

        [TestCase(Caller.Stranger)]
        [TestCase(Caller.CoachOfAnotherCategory)]
        [TestCase(Caller.NotTheCoach)]
        public async Task GetComments_CallerMayNotSeeTheRequest_ReturnsNone(Caller caller)
        {
            SignInAs(caller);

            ClassicAssert.IsEmpty(await _sut.GetComments(1));
        }

        // A closed browser tab cancels the request; the query stops with it.
        [Test]
        public async Task Get_RequestAborted_StopsTheQuery()
        {
            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _sut.Get(1, cancellationToken: new CancellationToken(true)));
        }

        [Test]
        public async Task PendingCount_ReturnsTheCountForTheCallersOrganization_AndPassesTheToken()
        {
            using var source = new CancellationTokenSource();
            _serviceRequestService
                .GetPendingCountAsync(Arg.Is<UserAndOrganizationDto>(u => u.OrganizationId == 1 && u.UserId == CurrentUserId), source.Token)
                .Returns(7);

            var result = await _sut.PendingCount(source.Token);

            Assert.That(result.GetContent<int>(), Is.EqualTo(7));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task GetPagedFiltered_RequestAborted_StopsTheQuery(bool isAdmin)
        {
            if (!isAdmin)
            {
                SignInAsRegularUser("Hardware");
            }

            await Assert.ThrowsAsync(
                Is.InstanceOf<OperationCanceledException>(),
                async () => await _sut.GetPagedFiltered(cancellationToken: new CancellationToken(true)));
        }

        [Test]
        public async Task GetPagedFiltered_RegularUser_PassesTheTokenToItsLookups()
        {
            SignInAsRegularUser("Hardware");
            using var source = new CancellationTokenSource();

            await _sut.GetPagedFiltered(cancellationToken: source.Token);

            await _permissionService.Received(1)
                .UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.ServiceRequest, source.Token);
            await _serviceRequestService.Received(1).GetCategoriesAsync(source.Token);
            await _serviceRequestService.Received(1).GetIdsNeedingMyApprovalAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<UserAndOrganizationDto>(), source.Token);
        }

        private static readonly string[] IdentityFieldNames =
        {
            "passwordHash", "securityStamp", "concurrencyStamp", "userName", "normalizedUserName", "email",
            "normalizedEmail", "emailConfirmed", "phoneNumber", "phoneNumberConfirmed", "twoFactorEnabled",
            "lockoutEnd", "lockoutEnabled", "accessFailedCount"
        };

        private static ServiceRequest RequestWithFullyLoadedRelations()
        {
            var organization = new Organization { Id = 2, Name = "Visma", BookAppAuthorizationGuid = "book-app-secret" };

            return new ServiceRequest
            {
                Id = 1,
                Title = "Broken laptop screen",
                EmployeeId = "requester",
                Employee = new ApplicationUser
                {
                    Id = "requester",
                    FirstName = "Ann",
                    LastName = "Smith",
                    PictureId = "ann.jpg",
                    UserName = "ann@example.com",
                    NormalizedUserName = "ANN@EXAMPLE.COM",
                    Email = "ann@example.com",
                    NormalizedEmail = "ANN@EXAMPLE.COM",
                    PhoneNumber = "+37060000000",
                    PasswordHash = "AQAAAAEAACcQAAAAEPasswordHash",
                    SecurityStamp = "SECURITYSTAMP",
                    ConcurrencyStamp = "CONCURRENCYSTAMP",
                    Organization = organization
                },
                Priority = new ServiceRequestPriority { Id = 1, Title = "Low" },
                Status = new ServiceRequestStatus { Id = 1, Title = "Open" },
                CategoryName = "Kudos",
                KudosShopItemId = 7,
                KudosShopItem = new KudosShopItem
                {
                    Id = 7,
                    Name = "Mug",
                    Price = 50,
                    Description = "Ceramic",
                    PictureId = "mug.jpg",
                    OrganizationId = 2,
                    Organization = organization
                }
            };
        }

        private static JObject ToApiJson(object value)
        {
            return JObject.FromObject(value, JsonSerializer.Create(ApiJsonSettings.Create()));
        }

        private static void AssertNoIdentityFields(JObject json)
        {
            var leaked = json.Descendants()
                .OfType<JProperty>()
                .Where(property => IdentityFieldNames.Contains(property.Name))
                .Select(property => property.Path)
                .ToList();

            ClassicAssert.IsEmpty(leaked, string.Join(", ", leaked));
            StringAssert.DoesNotContain("AQAAAAEAACcQAAAAEPasswordHash", json.ToString());
            StringAssert.DoesNotContain("SECURITYSTAMP", json.ToString());
            StringAssert.DoesNotContain("book-app-secret", json.ToString());
        }

        // The fields the requester had before, under the same names and values.
        private static void AssertDisplayOnlyRequester(JToken employee)
        {
            ClassicAssert.AreEqual(
                new[] { "firstName", "fullName", "id", "lastName", "pictureId" },
                ((JObject)employee).Properties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            ClassicAssert.AreEqual("requester", (string)employee["id"]);
            ClassicAssert.AreEqual("Ann", (string)employee["firstName"]);
            ClassicAssert.AreEqual("Smith", (string)employee["lastName"]);
            ClassicAssert.AreEqual("Ann Smith", (string)employee["fullName"]);
            ClassicAssert.AreEqual("ann.jpg", (string)employee["pictureId"]);
        }

        private static void AssertShopItemWithoutOrganization(JToken shopItem)
        {
            ClassicAssert.AreEqual(
                new[] { "description", "id", "name", "pictureId", "price" },
                ((JObject)shopItem).Properties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            ClassicAssert.AreEqual(7, (int)shopItem["id"]);
            ClassicAssert.AreEqual("Mug", (string)shopItem["name"]);
            ClassicAssert.AreEqual(50, (int)shopItem["price"]);
        }

        private static bool IsIdentityType(Type type)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                if (current.Namespace == typeof(IdentityUser).Namespace)
                {
                    return true;
                }
            }

            return false;
        }

        // Types a serializer can reach from the root through public properties,
        // looking through arrays, collections and nullables.
        private static HashSet<Type> ReachableTypes(Type root)
        {
            var seen = new HashSet<Type>();
            var pending = new Stack<Type>(new[] { root });

            while (pending.Count > 0)
            {
                var type = pending.Pop();
                if (type.HasElementType)
                {
                    pending.Push(type.GetElementType());
                }

                if (type.IsGenericType)
                {
                    foreach (var argument in type.GetGenericArguments())
                    {
                        pending.Push(argument);
                    }
                }

                if (type.IsPrimitive || type == typeof(string) || type.Namespace == "System" || !seen.Add(type))
                {
                    continue;
                }

                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    pending.Push(property.PropertyType);
                }
            }

            return seen;
        }

        private void SignInAsRegularUser(params string[] assigneeCategories)
        {
            _permissionService
                .UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(false);

            _serviceRequestService.GetCategoriesAsync(Arg.Any<CancellationToken>()).Returns(assigneeCategories
                .Select(name => new ServiceRequestCategoryDto
                {
                    Name = name,
                    Assignees = new[] { new ApplicationUserMinimalDto { Id = CurrentUserId } }
                })
                .ToList());
        }

        public enum Caller
        {
            Owner,
            Assignee,
            Admin,
            Stranger,
            Coach,
            CoachOfAnotherCategory,
            NotTheCoach
        }

        // Request 1 is Ann's, in the "Other" category. Admin is the fixture default.
        private void SignInAs(Caller caller)
        {
            switch (caller)
            {
                case Caller.Owner:
                    SignInAsRegularUser();
                    _requests[0].EmployeeId = CurrentUserId;
                    break;
                case Caller.Assignee:
                    SignInAsRegularUser("Other");
                    break;
                case Caller.Stranger:
                    SignInAsRegularUser("Hardware");
                    break;
                case Caller.Coach:
                    SignInAsManagerOfAnn(CurrentUserId, BusinessLayerConstants.AdditionalHardwareServiceCategory);
                    break;
                case Caller.CoachOfAnotherCategory:
                    SignInAsManagerOfAnn(CurrentUserId, "Other");
                    break;
                case Caller.NotTheCoach:
                    SignInAsManagerOfAnn("SomeoneElse", BusinessLayerConstants.AdditionalHardwareServiceCategory);
                    break;
            }
        }

        private void SignInAsManagerOfAnn(string managerId, string category)
        {
            SignInAsRegularUser();
            _requests[0].Employee.ManagerId = managerId;
            _requests[0].CategoryName = category;
        }

        private void SeedRequestsOwnedByCurrentUser()
        {
            _requests = new List<ServiceRequest>
            {
                Request(1, "Broken laptop screen", "Ann", "Smith", CurrentUserId),
                Request(2, "New keyboard", "Ann", "Smith", CurrentUserId)
            };
        }

        private static ServiceRequest Request(int id, string title, string firstName, string lastName, string employeeId = null)
        {
            return new ServiceRequest
            {
                Id = id,
                Title = title,
                EmployeeId = employeeId ?? firstName,
                Employee = new ApplicationUser { Id = firstName, FirstName = firstName, LastName = lastName },
                Priority = new ServiceRequestPriority { Title = "Low" },
                Status = new ServiceRequestStatus { Title = "Open" },
                CategoryName = "Other",
            };
        }

        private async Task<List<string>> SearchTitlesAsync(string search)
        {
            var page = await _sut.GetPagedFiltered(search: search);
            return page.PagedList.Select(request => request.Title).ToList();
        }

        private class ArrayOfUsers
        {
            public ApplicationUser[] Watchers { get; set; }
        }

        private class ListOfUsers
        {
            public List<ApplicationUser> Watchers { get; set; }
        }

        private class NestedUser
        {
            public ServiceRequestComment LastComment { get; set; }
        }
    }
}
