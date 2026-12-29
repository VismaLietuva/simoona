using MapsterMapper;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Kudos;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.ViewModels;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Presentation.Common.Controllers.Kudos;
using Shrooms.Presentation.WebViewModels.Models.Users.Kudos;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Tests.Extensions;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Shrooms.Tests.Controllers.WebApi
{
    [TestFixture]
    public class KudosControllerTests
    {
        private KudosController _kudosController;

        private IMapper _mapper;
        private IKudosService _kudosService;
        private IKudosExportService _kudosExportService;
        private IKudosCelebrationService _kudosCelebrationService;
        private IPermissionService _permissionService;

        [SetUp]
        public void TestInitializer()
        {
            _mapper = Substitute.For<IMapper>();
            _kudosService = Substitute.For<IKudosService>();
            _kudosExportService = Substitute.For<IKudosExportService>();
            _kudosCelebrationService = Substitute.For<IKudosCelebrationService>();
            _permissionService = Substitute.For<IPermissionService>();

            _kudosController = new KudosController(_mapper, _kudosService, _kudosExportService, _kudosCelebrationService, _permissionService);
            _kudosController.SetUpControllerForTesting();
        }

        [Test]
        public async Task GetKudosTypes_Should_Return_IEnumerable_Of_KudosType_ViewModel()
        {
            var userAndOrganization = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "fd798623-166c-412d-a060-369d4c7b90eb"
            };

            _kudosService.GetKudosTypesAsync(userAndOrganization).Returns(new List<KudosTypeDto> { new() });

            var response = await _kudosController.GetKudosTypes();

            Assert.That(response, Is.InstanceOf<IEnumerable<KudosTypeViewModel>>());
        }

        [Test]
        public async Task Kudos_GetKudosLog_Should_Return_View_Model()
        {
            // Arrange
            var filter = new KudosLogsFilterViewModel
            {
                Page = 1,
                SearchUserId = "1"
            };

            IEnumerable<MainKudosLogDto> kudosLogs = new List<MainKudosLogDto>
            {
                new()
                {
                    Id = 1
                }
            };

            var entries = new KudosLogsEntriesDto<MainKudosLogDto>
            {
                KudosLogs = kudosLogs
            };

            var dto = new KudosLogsFilterDto();

            _mapper.Map<KudosLogsFilterViewModel, KudosLogsFilterDto>(filter)
                .Returns(dto);

            _kudosService.GetKudosLogsAsync(null).ReturnsForAnyArgs(entries);

            // Act
            var response = await _kudosController.GetKudosLogs(filter);

            // Assert
            Assert.That(response, Is.InstanceOf<PagedViewModel<KudosLogViewModel>>());
        }

        [Test]
        public async Task AddKudosLog_UserIsAdminAndTotalPointsIsNotNull_AddKudosLogWithExplicitAmountIsInvoked()
        {
            // Arrange
            const int explicitAmount = 123456;
            var request = new AddKudosLogViewModel
            {
                TotalPointsPerReceiver = explicitAmount
            };

            var mappedRequest = new AddKudosLogDto();
            _mapper.Map<AddKudosLogViewModel, AddKudosLogDto>(request).Returns(mappedRequest);
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos)
                .Returns(true);

            // Act
            var result = await _kudosController.AddKudosLog(request);

            // Assert
            Assert.That(result, Is.InstanceOf<OkResult>());
            await _kudosService.Received(1).AddKudosLogAsync(mappedRequest, explicitAmount);
        }

        [Test]
        public async Task AddKudosLog_UserIsAdminButTotalPointsIsNull_AddKudosLogWithExplicitAmountIsInvoked()
        {
            // Arrange
            const int explicitAmount = 123456;
            var request = new AddKudosLogViewModel
            {
                TotalPointsPerReceiver = null
            };
            var mappedRequest = new AddKudosLogDto();
            _mapper.Map<AddKudosLogViewModel, AddKudosLogDto>(request).Returns(mappedRequest);
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos)
                .Returns(true);

            // Act
            var result = await _kudosController.AddKudosLog(request);

            // Assert
            Assert.That(result, Is.InstanceOf<OkResult>());
            await _kudosService.DidNotReceive().AddKudosLogAsync(mappedRequest, explicitAmount);
            await _kudosService.Received(1).AddKudosLogAsync(mappedRequest);
        }

        [Test]
        public async Task AddKudosLog_UserIsNotAdminAndTotalPointsIsNotNull_AddKudosLogInvoked()
        {
            // Arrange
            const int explicitAmount = 123456;
            var request = new AddKudosLogViewModel
            {
                TotalPointsPerReceiver = explicitAmount
            };

            var mappedRequest = new AddKudosLogDto();
            _mapper.Map<AddKudosLogViewModel, AddKudosLogDto>(request).Returns(mappedRequest);
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos)
                .Returns(false);

            // Act
            var result = await _kudosController.AddKudosLog(request);

            // Assert
            Assert.That(result, Is.InstanceOf<OkResult>());
            await _kudosService.DidNotReceive().AddKudosLogAsync(mappedRequest, explicitAmount);
            await _kudosService.Received(1).AddKudosLogAsync(mappedRequest);
        }

        private void ReturnEmptyUserKudosLogs()
        {
            _kudosService.GetUserKudosLogsAsync(default, default, default, default, default)
                .ReturnsForAnyArgs(new KudosLogsEntriesDto<KudosUserLogDto> { KudosLogs = new List<KudosUserLogDto>() });
            _mapper.Map<IEnumerable<KudosUserLogDto>, IEnumerable<KudosUserLogViewModel>>(null)
                .ReturnsForAnyArgs(new List<KudosUserLogViewModel>());
        }

        [Test]
        public async Task GetUserKudosLogs_Reveals_Hidden_Comments_To_The_Log_Owner()
        {
            ReturnEmptyUserKudosLogs();

            // The test controller is signed in as user "1".
            await _kudosController.GetUserKudosLogs("1");

            await _kudosService.Received(1).GetUserKudosLogsAsync("1", 1, Arg.Any<int>(), true, Arg.Any<IReadOnlyCollection<string>>());
        }

        [Test]
        public async Task GetUserKudosLogs_Reveals_Hidden_Comments_To_A_Kudos_Administrator()
        {
            ReturnEmptyUserKudosLogs();
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos).Returns(true);

            await _kudosController.GetUserKudosLogs("someone-else");

            await _kudosService.Received(1).GetUserKudosLogsAsync("someone-else", 1, Arg.Any<int>(), true, Arg.Any<IReadOnlyCollection<string>>());
        }

        [Test]
        public async Task GetUserKudosLogs_Hides_Comments_From_Other_Users()
        {
            ReturnEmptyUserKudosLogs();
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos).Returns(false);

            await _kudosController.GetUserKudosLogs("someone-else");

            await _kudosService.Received(1).GetUserKudosLogsAsync("someone-else", 1, Arg.Any<int>(), false, Arg.Any<IReadOnlyCollection<string>>());
        }

        [Test]
        public async Task GetApprovedKudosList_Hides_Comments_From_Other_Users()
        {
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Kudos).Returns(false);

            await _kudosController.GetApprovedKudosList("someone-else");

            await _kudosService.Received(1).GetApprovedKudosListAsync("someone-else", Arg.Any<int>(), false);
        }

        [Test]
        public async Task GetCelebration_Returns_What_The_Service_Found()
        {
            var asOf = DateTime.UtcNow;
            var entries = new List<KudosUserLogDto> { new() { Id = 7 } };
            var mappedEntries = new List<KudosUserLogViewModel> { new() { Id = 7 } };
            using var cancellation = new CancellationTokenSource();
            _kudosCelebrationService.GetAsync(Arg.Is<UserAndOrganizationDto>(userOrg => userOrg.UserId == "1"), cancellation.Token)
                .Returns(new KudosCelebrationDto { Entries = entries, Points = 9.5m, AsOf = asOf });
            _mapper.Map<IEnumerable<KudosUserLogDto>, IEnumerable<KudosUserLogViewModel>>(entries).Returns(mappedEntries);

            var celebration = await _kudosController.GetCelebration(cancellation.Token);

            Assert.That(celebration.Entries, Is.SameAs(mappedEntries));
            Assert.That(celebration.Points, Is.EqualTo(9.5m));
            Assert.That(celebration.AsOf, Is.EqualTo(asOf));
            Assert.That(celebration.IsFirstVisit, Is.False);
        }

        [Test]
        public async Task MarkCelebrationSeen_Records_The_Time_For_The_Current_User()
        {
            var seenAt = DateTime.UtcNow;

            var result = await _kudosController.MarkCelebrationSeen(new KudosCelebrationSeenViewModel { SeenAt = seenAt });

            Assert.That(result, Is.InstanceOf<NoContentResult>());
            await _kudosCelebrationService.Received(1).MarkSeenAsync(seenAt, Arg.Is<UserAndOrganizationDto>(userOrg => userOrg.UserId == "1"));
        }

        [Test]
        public async Task MarkCelebrationSeen_Without_A_Time_Is_A_Bad_Request()
        {
            var noBody = await _kudosController.MarkCelebrationSeen(null);
            var noTime = await _kudosController.MarkCelebrationSeen(new KudosCelebrationSeenViewModel());

            Assert.That(noBody, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(noTime, Is.InstanceOf<BadRequestObjectResult>());
            await _kudosCelebrationService.DidNotReceive().MarkSeenAsync(Arg.Any<DateTime>(), Arg.Any<UserAndOrganizationDto>());
        }

        [Test]
        public async Task GetApprovedKudosList_Reveals_Hidden_Comments_To_The_Log_Owner()
        {
            await _kudosController.GetApprovedKudosList();

            await _kudosService.Received(1).GetApprovedKudosListAsync("1", Arg.Any<int>(), true);
        }
    }
}
