using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MapsterMapper;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Kudos;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Exceptions.Exceptions.Kudos;
using Shrooms.Domain.Services.FilterPresets;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.ServiceValidators.Validators.Kudos;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.DomainService
{
    public class KudosServiceTests
    {
        private IKudosService _kudosService;
        private DbSet<KudosLog> _kudosLogsDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<KudosType> _kudosTypesDbSet;
        private DbSet<Organization> _organizationDbSet;
        private DbSet<ServiceRequest> _serviceRequestsDbSet;
        private IFilterPresetService _filterPresetService;
        private IUnitOfWork2 _uow;
        private IMapper _mapper;
        private IApplicationSettings _settings;

        [SetUp]
        public void TestInitializer()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _mapper = ModelMapper.Create();
            _settings = Substitute.For<IApplicationSettings>();
            _settings.KudosAvailableToSendPerMonth.Returns((int?)50);

            _kudosLogsDbSet = Substitute.For<DbSet<KudosLog>, IQueryable<KudosLog>, IAsyncEnumerable<KudosLog>>();
            _kudosLogsDbSet.SetDbSetDataForAsync(MockKudosLogs());

            _usersDbSet = Substitute.For<DbSet<ApplicationUser>, IQueryable<ApplicationUser>, IAsyncEnumerable<ApplicationUser>>();
            _usersDbSet.SetDbSetDataForAsync(MockUsers());

            _kudosTypesDbSet = Substitute.For<DbSet<KudosType>, IQueryable<KudosType>, IAsyncEnumerable<KudosType>>();
            _kudosTypesDbSet.SetDbSetDataForAsync(MockKudosTypes());

            _organizationDbSet = Substitute.For<DbSet<Organization>, IQueryable<Organization>, IAsyncEnumerable<Organization>>();
            _organizationDbSet.SetDbSetDataForAsync(MockOrganization());

            _serviceRequestsDbSet = Substitute.For<DbSet<ServiceRequest>, IQueryable<ServiceRequest>, IAsyncEnumerable<ServiceRequest>>();
            _serviceRequestsDbSet.SetDbSetDataForAsync(new List<ServiceRequest>().AsQueryable());

            MockFindMethod();

            _uow.GetDbSet<ServiceRequest>().Returns(_serviceRequestsDbSet);
            _uow.GetDbSet<KudosLog>().Returns(_kudosLogsDbSet);
            _uow.GetDbSet<ApplicationUser>().Returns(_usersDbSet);
            _uow.GetDbSet<KudosType>().Returns(_kudosTypesDbSet);
            _uow.GetDbSet<Organization>().Returns(_organizationDbSet);

            var uow2 = Substitute.For<IUnitOfWork>();

            var kudosServiceValidation = MockServiceValidator();
            var permissionService = MockPermissionService();
            var roleService = Substitute.For<IRoleService>();
            var asyncRunner = Substitute.For<IAsyncRunner>();

            _filterPresetService = Substitute.For<IFilterPresetService>();

            MockRoleService(roleService);

            _kudosService = new KudosService(
                _uow,
                uow2,
                _mapper,
                permissionService,
                kudosServiceValidation,
                asyncRunner,
                _filterPresetService,
                _settings,
                new LikeToggleService(_uow));
        }

        #region GetKudosLogs

        [Test]
        public async Task Should_Return_All_Kudos_Logs()
        {
            var filter = new KudosLogsFilterDto
            {
                OrganizationId = 2,
                Page = 1,
                Status = BusinessLayerConstants.KudosStatusAllFilter,
                UserId = "testUserId",
                SortBy = "Created",
                SortOrder = "desc"
            };

            var result = await _kudosService.GetKudosLogsAsync(filter);

            Assert.That(result.TotalKudosCount, Is.EqualTo(4));
        }

        [Test]
        public async Task Should_Return_Kudos_Logs_Filtered_By_Status_Approved()
        {
            var filter = new KudosLogsFilterDto
            {
                OrganizationId = 2,
                Page = 1,
                Status = "Approved",
                UserId = "testUserId",
                SortBy = "Created",
                SortOrder = "desc"
            };

            var result = await _kudosService.GetKudosLogsAsync(filter);

            Assert.That(result.TotalKudosCount, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Return_Return_All_Kudos_Logs_With_Organization_Filter()
        {
            MockKudosLogsForOrganizationTest();
            var filter = new KudosLogsFilterDto
            {
                OrganizationId = 2,
                Page = 1,
                Status = BusinessLayerConstants.KudosStatusAllFilter,
                SortBy = "Created",
                SortOrder = "desc"
            };

            var result = await _kudosService.GetKudosLogsAsync(filter);

            Assert.That(result.KudosLogs.Count(), Is.EqualTo(1));
            Assert.That(result.KudosLogs.First().Id, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Return_Specific_User_Kudos_Logs()
        {
            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true);

            Assert.That(result.TotalKudosCount, Is.EqualTo(3));
        }

        [Test]
        public async Task Should_Name_The_User_A_Log_Sent_Points_To()
        {
            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true);

            var withRecipient = result.KudosLogs.First(log => log.Id == 3);
            var withoutRecipient = result.KudosLogs.First(log => log.Id == 1);

            Assert.Multiple(() =>
            {
                Assert.That(withRecipient.SentTo.Id, Is.EqualTo("testUserId2"));
                Assert.That(withRecipient.SentTo.FullName, Is.EqualTo("second user"));
                Assert.That(withRecipient.SentTo.PictureId, Is.EqualTo("second.jpg"));
                Assert.That(withoutRecipient.SentTo.Id, Is.Empty);
                Assert.That(withoutRecipient.SentTo.FullName, Is.Empty);
            });
        }

        [Test]
        public async Task Should_Return_User_Kudos_Logs_With_Likes()
        {
            var logs = MockKudosLogs().ToList();
            logs.First(log => log.Id == 3).Likes = new LikesCollection
            {
                new Like("testUserId3", LikeTypeEnum.Congrats),
                new Like("deletedUserId", LikeTypeEnum.Like)
            };
            _kudosLogsDbSet.SetDbSetDataForAsync(logs.AsQueryable());

            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true);

            var liked = result.KudosLogs.First(log => log.Id == 3);
            var unliked = result.KudosLogs.First(log => log.Id == 1);

            Assert.Multiple(() =>
            {
                // Likes from users that no longer exist are filtered out.
                Assert.That(liked.Likes.Count(), Is.EqualTo(1));
                Assert.That(liked.Likes.First().UserId, Is.EqualTo("testUserId3"));
                Assert.That(liked.Likes.First().Type, Is.EqualTo(LikeTypeEnum.Congrats));
                Assert.That(liked.Likes.First().FullName, Is.Not.Empty);
                Assert.That(unliked.Likes, Is.Empty);
            });
        }

        [Test]
        public async Task Should_Return_Only_Matching_Type_When_User_Kudos_Logs_Are_Filtered()
        {
            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true, new[] { "Type1" });

            Assert.Multiple(() =>
            {
                Assert.That(result.TotalKudosCount, Is.EqualTo(2));
                Assert.That(result.KudosLogs.Count(), Is.EqualTo(2));
                Assert.That(result.KudosLogs.All(log => log.Type.Name == "Type1"), Is.True);
            });
        }

        [Test]
        public async Task Should_Return_Every_Selected_Type_When_User_Kudos_Logs_Are_Filtered_By_Several()
        {
            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true, new[] { "Type1", "Type2" });

            Assert.That(result.TotalKudosCount, Is.EqualTo(3));
        }

        [Test]
        public async Task Should_Return_All_Types_When_User_Kudos_Logs_Filter_Is_Not_Set()
        {
            var unfiltered = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true);
            var empty = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true, new string[0]);
            var blank = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true, new[] { "  " });

            Assert.Multiple(() =>
            {
                Assert.That(unfiltered.TotalKudosCount, Is.EqualTo(3));
                Assert.That(empty.TotalKudosCount, Is.EqualTo(3));
                Assert.That(blank.TotalKudosCount, Is.EqualTo(3));
            });
        }

        [Test]
        public async Task Should_Treat_All_As_An_Ordinary_Type_Name_When_Filtering_User_Kudos_Logs()
        {
            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true, new[] { BusinessLayerConstants.KudosFilteringTypeAllFilter });

            Assert.That(result.TotalKudosCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Return_Specific_User_Kudos_Logs_With_Organization_Filter()
        {
            MockKudosLogsForOrganizationTest();
            var result = await _kudosService.GetUserKudosLogsAsync("UserId", 1, 1, true);

            Assert.That(result.KudosLogs.Count(), Is.EqualTo(1));
            Assert.That(result.KudosLogs.First().Id, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Return_Last_Five_Approved_Kudos_Logs()
        {
            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2
            };

            var result = await _kudosService.GetLastKudosLogsForWallAsync(userAndOrg);

            Assert.That(result.Count(), Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Return_Kudos_Logs_For_Wall_With_Organization_Filter()
        {
            MockKudosLogsForOrganizationTest();
            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "UserId"
            };

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(userAndOrg)).ToList();

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First().Comment, Is.EqualTo("Comment2"));
        }

        [Test]
        public async Task Should_Return_Wall_Kudos_Logs_With_Id_And_Likes()
        {
            var log = new KudosLog
            {
                Status = KudosStatus.Approved,
                Id = 10,
                EmployeeId = "testUserId",
                Employee = new ApplicationUser
                {
                    Id = "testUserId",
                    FirstName = "name",
                    LastName = "surname"
                },
                KudosTypeName = "Type2",
                KudosSystemType = KudosTypeEnum.Ordinary,
                OrganizationId = 2,
                CreatedBy = "testUserId2",
                Comments = "With likes",
                Likes = new LikesCollection
                {
                    new Like("testUserId3", LikeTypeEnum.Congrats),
                    new Like("deletedUserId", LikeTypeEnum.Like)
                }
            };

            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            var userAndOrg = new UserAndOrganizationDto { OrganizationId = 2 };

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(userAndOrg)).ToList();

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First().Id, Is.EqualTo(10));
            // Likes from users that no longer exist are filtered out.
            var likes = result.First().Likes.ToList();
            Assert.That(likes.Count, Is.EqualTo(1));
            Assert.That(likes.First().UserId, Is.EqualTo("testUserId3"));
            Assert.That(likes.First().Type, Is.EqualTo(LikeTypeEnum.Congrats));
            Assert.That(likes.First().FullName, Is.Not.Empty);
        }

        [Test]
        public async Task Should_Return_Emoji_Name_Of_Wall_Kudos_Log_Reactions()
        {
            var log = ApprovedKudosLogForLikes();
            log.Employee = new ApplicationUser { Id = "testUserId", FirstName = "name", LastName = "surname" };
            log.Likes = new LikesCollection { new Like("testUserId3", LikeTypeEnum.Emoji, "party-parrot") };
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(new UserAndOrganizationDto { OrganizationId = 2 })).ToList();

            Assert.That(result.Single().Likes.Single().Type, Is.EqualTo(LikeTypeEnum.Emoji));
            Assert.That(result.Single().Likes.Single().EmojiName, Is.EqualTo("party-parrot"));
        }

        [Test]
        public async Task Should_Add_Emoji_Reaction_To_Kudos_Log()
        {
            var log = ApprovedKudosLogForLikes();
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Emoji, EmojiName = "tada" },
                new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 });

            Assert.That(log.Likes.Single().EmojiName, Is.EqualTo("tada"));
        }

        [Test]
        public async Task Should_Like_Kudos_Log()
        {
            var log = ApprovedKudosLogForLikes();
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 });

            Assert.That(log.Likes.Count, Is.EqualTo(1));
            Assert.That(log.Likes.First().UserId, Is.EqualTo("testUserId3"));
        }

        [Test]
        public async Task Should_Unlike_Kudos_Log()
        {
            var log = ApprovedKudosLogForLikes();
            log.Likes = new LikesCollection { new Like("testUserId3", LikeTypeEnum.Like) };
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 });

            Assert.That(log.Likes.Count, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Add_Second_Kudos_Log_Reaction_Of_Different_Type()
        {
            var log = ApprovedKudosLogForLikes();
            log.Likes = new LikesCollection { new Like("testUserId3", LikeTypeEnum.Like) };
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Love },
                new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 });

            Assert.That(log.Likes.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Throw_When_Liking_Nonexistent_Kudos_Log()
        {
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog>().AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Like },
                    new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 }));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_When_Liking_Pending_Kudos_Log()
        {
            var log = ApprovedKudosLogForLikes();
            log.Status = KudosStatus.Pending;
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Like },
                    new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 2 }));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_When_Liking_Kudos_Log_From_Other_Organization()
        {
            var log = ApprovedKudosLogForLikes();
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _kudosService.ToggleLikeAsync(new AddLikeDto { Id = 10, Type = LikeTypeEnum.Like },
                    new UserAndOrganizationDto { UserId = "testUserId3", OrganizationId = 1 }));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Return_Requested_Number_Of_Wall_Kudos_Logs_Newest_First()
        {
            _kudosLogsDbSet.SetDbSetDataForAsync(ApprovedWallKudosLogs(12).AsQueryable());

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(new UserAndOrganizationDto { OrganizationId = 2 }, 10)).ToList();

            Assert.That(result.Select(log => log.Id), Is.EqualTo(new[] { 12, 11, 10, 9, 8, 7, 6, 5, 4, 3 }));
        }

        [Test]
        public async Task Should_Return_Wall_Kudos_Logs_Older_Than_Cursor()
        {
            _kudosLogsDbSet.SetDbSetDataForAsync(ApprovedWallKudosLogs(12).AsQueryable());

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(new UserAndOrganizationDto { OrganizationId = 2 }, 5, 8)).ToList();

            Assert.That(result.Select(log => log.Id), Is.EqualTo(new[] { 7, 6, 5, 4, 3 }));
        }

        [Test]
        public async Task Should_Page_Wall_Kudos_Logs_By_Created_When_Ids_Are_Out_Of_Order()
        {
            var created = new DateTime(2026, 11, 1, 12, 0, 0);
            var logs = new List<KudosLog>
            {
                ApprovedWallKudosLog(1, created.AddHours(3)),
                ApprovedWallKudosLog(2, created.AddHours(1)),
                ApprovedWallKudosLog(3, created.AddHours(2)),
                ApprovedWallKudosLog(4, created.AddHours(2))
            };
            _kudosLogsDbSet.SetDbSetDataForAsync(logs.AsQueryable());

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(new UserAndOrganizationDto { OrganizationId = 2 }, 5, 4)).ToList();

            Assert.That(result.Select(log => log.Id), Is.EqualTo(new[] { 3, 2 }));
        }

        [Test]
        public async Task Should_Fall_Back_To_Id_When_Wall_Kudos_Log_Cursor_Is_Missing()
        {
            var logs = ApprovedWallKudosLogs(6).Where(log => log.Id != 4).ToList();
            _kudosLogsDbSet.SetDbSetDataForAsync(logs.AsQueryable());

            var result = (await _kudosService.GetLastKudosLogsForWallAsync(new UserAndOrganizationDto { OrganizationId = 2 }, 5, 4)).ToList();

            Assert.That(result.Select(log => log.Id), Is.EqualTo(new[] { 3, 2, 1 }));
        }

        private static List<KudosLog> ApprovedWallKudosLogs(int count)
        {
            var start = new DateTime(2026, 11, 1, 12, 0, 0);
            return Enumerable.Range(1, count)
                .Select(id => ApprovedWallKudosLog(id, start.AddHours(id)))
                .ToList();
        }

        private static KudosLog ApprovedWallKudosLog(int id, DateTime created)
        {
            var log = ApprovedKudosLogForLikes();
            log.Id = id;
            log.Created = created;
            log.Employee = new ApplicationUser { Id = "testUserId", FirstName = "name", LastName = "surname" };
            return log;
        }

        private static KudosLog ApprovedKudosLogForLikes()
        {
            return new KudosLog
            {
                Status = KudosStatus.Approved,
                Id = 10,
                EmployeeId = "testUserId",
                KudosTypeName = "Type2",
                KudosSystemType = KudosTypeEnum.Ordinary,
                OrganizationId = 2,
                CreatedBy = "testUserId2"
            };
        }

        [Test]
        public async Task Should_Return_Kudos_Logs_For_Pie_Chart_With_Organization_Filter()
        {
            MockKudosLogsForPieChart();
            var result = (await _kudosService.GetKudosPieChartDataAsync(1, "UserId")).ToList();
            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First().Value, Is.EqualTo(3));
        }

        [Test]
        public async Task Should_Return_Kudos_Logs_For_Pie_Chart_With_Organization_Filter_2()
        {
            MockKudosLogsForPieChart();
            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();
            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.First().Value, Is.EqualTo(2));
            Assert.That(result.ToArray()[1].Value, Is.EqualTo(10));
            Assert.That(result.ToArray()[1].Name, Is.EqualTo("Type2"));
        }

        [Test]
        public async Task Should_Group_Pie_Chart_Slices_By_Stored_Name_Regardless_Of_System_Type()
        {
            var logs = new List<KudosLog>
            {
                PieChartLog(1, "Other", KudosTypeEnum.Ordinary, 2),
                PieChartLog(2, "Other", KudosTypeEnum.Other, 3)
            };
            _kudosLogsDbSet.SetDbSetDataForAsync(logs.AsQueryable());

            var forward = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();

            logs.Reverse();
            _kudosLogsDbSet.SetDbSetDataForAsync(logs.AsQueryable());
            var reversed = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(forward.Count, Is.EqualTo(1));
                Assert.That(forward.Single().TypeName, Is.EqualTo("Other"));
                Assert.That(forward.Single().Value, Is.EqualTo(5));
                Assert.That(reversed.Single().Name, Is.EqualTo(forward.Single().Name));
            });
        }

        private static KudosLog PieChartLog(int id, string typeName, KudosTypeEnum systemType, decimal points)
        {
            return new KudosLog
            {
                Id = id,
                EmployeeId = "UserId",
                OrganizationId = 2,
                Status = KudosStatus.Approved,
                KudosTypeName = typeName,
                KudosSystemType = systemType,
                Points = points,
                Comments = string.Empty
            };
        }

        [Test]
        public async Task Should_Exclude_Refund_Logs_From_Pie_Chart()
        {
            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog>
            {
                PieChartLog(1, "Other", KudosTypeEnum.Ordinary, 10),
                PieChartLog(2, "Refund", KudosTypeEnum.Refund, 9)
            }.AsQueryable());

            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(result.Count, Is.EqualTo(1));
                Assert.That(result.Single().TypeName, Is.EqualTo("Other"));
                Assert.That(result.Sum(slice => slice.Value), Is.EqualTo(10));
            });
        }

        [Test]
        public async Task Should_Exclude_Basket_Donation_Logs_From_Pie_Chart()
        {
            var donation = PieChartLog(2, "Other", KudosTypeEnum.Ordinary, 5);
            donation.KudosBasketId = 1;

            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog>
            {
                PieChartLog(1, "Other", KudosTypeEnum.Ordinary, 10),
                donation
            }.AsQueryable());

            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();

            Assert.That(result.Single().Value, Is.EqualTo(10));
        }

        [Test]
        public async Task Should_Exclude_Pie_Chart_Logs_Created_Before_The_Employment_Date()
        {
            var employmentDate = DateTime.UtcNow.AddMonths(-1);
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser>
            {
                new ApplicationUser
                {
                    Id = "PieUserId",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US" },
                    EmploymentDate = employmentDate
                }
            }.AsQueryable());

            var before = PieChartLog(1, "Before", KudosTypeEnum.Ordinary, 7);
            before.EmployeeId = "PieUserId";
            before.Created = employmentDate.AddDays(-1);

            var after = PieChartLog(2, "After", KudosTypeEnum.Ordinary, 3);
            after.EmployeeId = "PieUserId";
            after.Created = employmentDate.AddDays(1);

            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { before, after }.AsQueryable());

            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "PieUserId")).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(result.Count, Is.EqualTo(1));
                Assert.That(result.Single().TypeName, Is.EqualTo("After"));
                Assert.That(result.Single().Value, Is.EqualTo(3));
            });
        }

        [Test]
        public async Task Should_Not_Blank_The_Pie_Chart_When_The_Employment_Date_Is_Missing()
        {
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser>
            {
                new ApplicationUser
                {
                    Id = "NoDateUserId",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US" },
                    EmploymentDate = null
                }
            }.AsQueryable());

            var log = PieChartLog(1, "Other", KudosTypeEnum.Ordinary, 4);
            log.EmployeeId = "NoDateUserId";
            log.Created = DateTime.UtcNow.AddYears(-5);

            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog> { log }.AsQueryable());

            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "NoDateUserId")).ToList();

            Assert.That(result.Single().Value, Is.EqualTo(4));
        }

        [Test]
        public async Task Should_Return_Pie_Chart_Slices_In_A_Deterministic_Order()
        {
            MockKudosLogsForPieChart();
            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();
            var names = result.Select(slice => slice.TypeName).ToList();
            Assert.That(names, Is.EqualTo(names.OrderBy(name => name, StringComparer.Ordinal).ToList()));
        }

        [Test]
        public async Task Should_Expose_Untranslated_Type_Name_On_Pie_Chart_Slices()
        {
            MockKudosLogsForPieChart();
            var result = (await _kudosService.GetKudosPieChartDataAsync(2, "UserId")).ToList();

            Assert.That(result.All(slice => !string.IsNullOrEmpty(slice.TypeName)), Is.True);
            Assert.That(result.ToArray()[1].TypeName, Is.EqualTo("Type2"));
        }

        [Test]
        public async Task Should_Return_Approved_Kudos_Logs_With_Organization_Filter()
        {
            await _usersDbSet.FindAsync("CreatedUserId");

            MockKudosLogsForApprovedList();
            var result = (await _kudosService.GetApprovedKudosListAsync("UserId", 1, true)).ToList();
            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First().Comments, Is.EqualTo("Comment2"));
            Assert.That(result.First().Sender.Id, Is.EqualTo("CreatedUserId"));
        }

        [Test]
        public async Task Should_Return_Approved_Kudos_Logs_With_Organization_Filter_2()
        {
            MockKudosLogsForApprovedList();
            var result = (await _kudosService.GetApprovedKudosListAsync("UserId", 2, true)).ToList();
            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.First().Comments, Is.EqualTo("Comment1"));
            Assert.That(result.First().Sender.Id, Is.EqualTo("CreatedUserId"));
            Assert.That(result.ToArray()[1].Comments, Is.EqualTo("Comment3"));
        }

        #endregion

        #region Hidden comments

        [Test]
        public async Task Should_Blank_Hidden_Comment_In_User_Logs_For_A_Viewer_Without_Access()
        {
            MockMinusLogsWithOneHiddenComment();

            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, false);

            var hidden = result.KudosLogs.Single(log => log.Id == 1);
            var visible = result.KudosLogs.Single(log => log.Id == 2);
            Assert.That(hidden.Comment, Is.Empty);
            Assert.That(hidden.IsCommentHidden, Is.True);
            Assert.That(visible.Comment, Is.EqualTo("Public purchase"));
            Assert.That(visible.IsCommentHidden, Is.False);
        }

        [Test]
        public async Task Should_Keep_Hidden_Comment_In_User_Logs_For_A_Viewer_With_Access()
        {
            MockMinusLogsWithOneHiddenComment();

            var result = await _kudosService.GetUserKudosLogsAsync("testUserId", 1, 2, true);

            var hidden = result.KudosLogs.Single(log => log.Id == 1);
            Assert.That(hidden.Comment, Is.EqualTo("Secret purchase"));
            Assert.That(hidden.IsCommentHidden, Is.True);
        }

        [Test]
        public async Task Should_Blank_Hidden_Comment_In_Approved_List_For_A_Viewer_Without_Access()
        {
            MockMinusLogsWithOneHiddenComment();

            var result = (await _kudosService.GetApprovedKudosListAsync("testUserId", 2, false)).ToList();

            Assert.That(result.Single(log => log.IsCommentHidden).Comments, Is.Empty);
            Assert.That(result.Single(log => !log.IsCommentHidden).Comments, Is.EqualTo("Public purchase"));
        }

        [Test]
        public async Task Should_Keep_Hidden_Comment_In_Approved_List_For_A_Viewer_With_Access()
        {
            MockMinusLogsWithOneHiddenComment();

            var result = (await _kudosService.GetApprovedKudosListAsync("testUserId", 2, true)).ToList();

            Assert.That(result.Single(log => log.IsCommentHidden).Comments, Is.EqualTo("Secret purchase"));
        }

        [Test]
        public async Task Should_Hide_Minus_Comment_When_Its_Service_Request_Is_Hidden()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 2, EmployeeId = "testUserId3", IsKudosCommentHidden = true });

            await _kudosService.AddKudosLogAsync(MinusDeduction(serviceRequestId: 7));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log => log.KudosSystemType == KudosTypeEnum.Minus && log.IsCommentHidden));
        }

        [Test]
        public async Task Should_Not_Hide_Minus_Comment_When_Its_Service_Request_Is_Public()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 2, EmployeeId = "testUserId3", IsKudosCommentHidden = false });

            await _kudosService.AddKudosLogAsync(MinusDeduction(serviceRequestId: 7));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log => log.KudosSystemType == KudosTypeEnum.Minus && !log.IsCommentHidden));
        }

        [Test]
        public async Task Should_Not_Hide_Minus_Comment_When_No_Service_Request_Is_Given()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 2, EmployeeId = "testUserId3", IsKudosCommentHidden = true });

            await _kudosService.AddKudosLogAsync(MinusDeduction(serviceRequestId: null));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log => log.KudosSystemType == KudosTypeEnum.Minus && !log.IsCommentHidden));
        }

        [Test]
        public async Task Should_Not_Hide_Minus_Comment_When_Service_Request_Belongs_To_Another_User()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 2, EmployeeId = "testUserId4", IsKudosCommentHidden = true });

            await _kudosService.AddKudosLogAsync(MinusDeduction(serviceRequestId: 7));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log => log.KudosSystemType == KudosTypeEnum.Minus && !log.IsCommentHidden));
        }

        [Test]
        public async Task Should_Not_Hide_Minus_Comment_When_Service_Request_Is_From_Another_Organization()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 3, EmployeeId = "testUserId3", IsKudosCommentHidden = true });

            await _kudosService.AddKudosLogAsync(MinusDeduction(serviceRequestId: 7));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log => log.KudosSystemType == KudosTypeEnum.Minus && !log.IsCommentHidden));
        }

        [Test]
        public async Task Should_Never_Hide_The_Comment_Of_A_Log_That_Is_Not_A_Deduction()
        {
            MockServiceRequests(new ServiceRequest { Id = 7, OrganizationId = 2, EmployeeId = "testUserId3", IsKudosCommentHidden = true });
            var kudosLog = MinusDeduction(serviceRequestId: 7);
            kudosLog.PointsTypeId = 3;

            await _kudosService.AddKudosLogAsync(kudosLog);

            _kudosLogsDbSet.DidNotReceive().Add(Arg.Is<KudosLog>(log => log.IsCommentHidden));
        }

        #endregion

        #region GetKudosTypes

        [Test]
        public async Task Should_Return_All_Kudos_Types()
        {
            var userAndOrg = new UserAndOrganizationDto
            {
                UserId = "testUserId2"
            };

            var types = await _kudosService.GetKudosTypesAsync(userAndOrg);
            Assert.That(types.Count(), Is.EqualTo(5));
        }

        [Test]
        public async Task Should_Return_Basic_Kudos_Types()
        {
            var userAndOrg = new UserAndOrganizationDto
            {
                UserId = "testUserId"
            };

            var types = await _kudosService.GetKudosTypesAsync(userAndOrg);
            Assert.That(types.Count(), Is.EqualTo(5));
        }

        [Test]
        public async Task Should_Return_Active_Kudos_Types()
        {
            var userAndOrg = new UserAndOrganizationDto
            {
                UserId = "testUserId"
            };

            var types = await _kudosService.GetKudosTypesAsync(userAndOrg);
            Assert.That(types.Any(type => type.IsActive), Is.True);
        }

        #endregion

        #region UpdateKudosLogs

        [Test]
        public async Task Should_Throw_When_Approving_Other_Organization_Log()
        {
            MockKudosLogsForUpdate();

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "UserId"
            };

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await _kudosService.ApproveKudosAsync(1, userAndOrg));
        }

        [Test]
        public async Task Should_Return_When_Kudos_Log_Was_Not_Approved()
        {
            MockKudosLogsForUpdate();

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "UserId2"
            };

            await _kudosService.ApproveKudosAsync(1, userAndOrg);
            Assert.That(_kudosLogsDbSet.First().Employee.RemainingKudos, Is.EqualTo(_kudosLogsDbSet.First().Points));
            Assert.That(_kudosLogsDbSet.First().Status, Is.EqualTo(KudosStatus.Approved));
        }

        [Test]
        public async Task Should_Return_If_Rejection_Doesnt_Update_Status()
        {
            var kudosRejectDto = new KudosRejectDto
            {
                OrganizationId = 2,
                UserId = "testUserId",
                Id = 1,
                KudosRejectionMessage = "testMessage"
            };

            await _kudosService.RejectKudosAsync(kudosRejectDto);

            var log = await _kudosLogsDbSet.FirstAsync(x => x.Id == 1);
            Assert.That(log.Status, Is.EqualTo(KudosStatus.Rejected));
            Assert.That(log.RejectionMessage, Is.EqualTo("testMessage"));
        }

        [Test]
        public async Task Should_Throw_When_Rejecting_Other_Organization_Log()
        {
            MockKudosLogsForUpdate();

            var kudosRejectDto = new KudosRejectDto
            {
                OrganizationId = 1,
                UserId = "testUserId",
                Id = 1,
                KudosRejectionMessage = "testMessage"
            };

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await _kudosService.RejectKudosAsync(kudosRejectDto));
        }

        [Test]
        public void Should_Update_User_Profile_Kudos_Depending_On_Logs()
        {
            var user = new ApplicationUser
            {
                Id = "Id",
                EmploymentDate = DateTime.UtcNow.AddDays(-10)
            };

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "userId"
            };

            MockKudosLogsForProfileUpdate();

            _kudosService.UpdateProfileKudosAsync(user, userOrg);
            Assert.That(user.TotalKudos, Is.EqualTo(11));
            Assert.That(user.RemainingKudos, Is.EqualTo(9));
            Assert.That(user.SpentKudos, Is.EqualTo(2));
        }

        [TestCase(2429.92, 2060.92, 2430, 2061, 369)]
        [TestCase(20, 0.4, 20, 0, 20)]
        [TestCase(20.5, 0, 21, 0, 21)]
        public async Task Should_Round_User_Profile_Kudos_To_Whole_Numbers(
            decimal received,
            decimal spent,
            decimal expectedTotal,
            decimal expectedSpent,
            decimal expectedRemaining)
        {
            var user = new ApplicationUser
            {
                Id = "Id",
                EmploymentDate = DateTime.UtcNow.AddDays(-10)
            };

            _kudosLogsDbSet.SetDbSetDataForAsync(new List<KudosLog>
            {
                ProfileLog(1, KudosTypeEnum.Ordinary, received),
                ProfileLog(2, KudosTypeEnum.Minus, spent)
            }.AsQueryable());

            await _kudosService.UpdateProfileKudosAsync(user, new UserAndOrganizationDto { OrganizationId = 1, UserId = "userId" });

            Assert.Multiple(() =>
            {
                Assert.That(user.TotalKudos, Is.EqualTo(expectedTotal));
                Assert.That(user.SpentKudos, Is.EqualTo(expectedSpent));
                Assert.That(user.RemainingKudos, Is.EqualTo(expectedRemaining));
            });
        }

        private static KudosLog ProfileLog(int id, KudosTypeEnum type, decimal points) =>
            new()
            {
                Status = KudosStatus.Approved,
                Id = id,
                EmployeeId = "Id",
                KudosTypeName = type.ToString(),
                KudosSystemType = type,
                OrganizationId = 1,
                Created = DateTime.UtcNow,
                Points = points
            };

        #endregion

        #region AddKudosLogs

        //Checks if permission validation for minus kudos operation works properly.
        [Test]
        public async Task Should_Return_If_User_Has_No_Permission()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 1,
                UserId = "testUserId",
                ReceivingUserIds = new List<string> { "testUserId" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await Assert.ThrowsAsync<KudosException>(async () => await _kudosService.AddKudosLogAsync(kudosLog));
        }

        //Checks if kudos logs has been saved for kudos minus operation.
        [Test]
        public async Task Should_Return_If_Kudos_Logs_Has_Not_Been_Saved_1()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 5,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await _kudosService.AddKudosLogAsync(kudosLog);
            _kudosLogsDbSet.Received(2).Add(Arg.Any<KudosLog>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public void AddKudosLog_OverridenPointsAmountPassed_SaveTriggeredWithExplicitAmount()
        {
            // Arrange
            const int explicitAmount = 1234564;
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            // Act
            _kudosService.AddKudosLogAsync(kudosLog, explicitAmount);

            // Assert
            _kudosLogsDbSet.Received(4).Add(Arg.Is<KudosLog>(l => l.Points == explicitAmount));
        }

        //Checks if kudos logs has been saved for kudos send operation.
        [Test]
        public async Task Should_Return_If_Kudos_Logs_Has_Not_Been_Saved_2()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await _kudosService.AddKudosLogAsync(kudosLog);
            _kudosLogsDbSet.Received(4).Add(Arg.Any<KudosLog>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        [Test]
        public async Task Should_Record_The_Receiver_On_The_Deduction_Mirroring_A_Send()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await _kudosService.AddKudosLogAsync(kudosLog);

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log =>
                log.KudosSystemType == KudosTypeEnum.Minus &&
                log.EmployeeId == "testUserId2" &&
                log.SentToId == "testUserId3"));

            _kudosLogsDbSet.Received(1).Add(Arg.Is<KudosLog>(log =>
                log.KudosSystemType == KudosTypeEnum.Minus &&
                log.EmployeeId == "testUserId2" &&
                log.SentToId == "testUserId4"));

            _kudosLogsDbSet.Received(2).Add(Arg.Is<KudosLog>(log =>
                log.KudosSystemType == KudosTypeEnum.Send && log.SentToId == null));
        }

        //Checks if available kudos validation for send kudos operation works properly.
        [Test]
        public async Task Should_Return_If_User_Has_No_Available_Kudos()
        {
            _kudosTypesDbSet.SetDbSetDataForAsync(MockKudosTypes());
            _kudosLogsDbSet.SetDbSetDataForAsync(MockKudosLogs());

            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4", "testUserId" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await Assert.ThrowsAsync<KudosException>(async () => await _kudosService.AddKudosLogAsync(kudosLog));
        }

        [Test]
        public async Task Should_Return_When_User_Sends_Kudos_To_Himself()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId2" },
                MultiplyBy = 1,
                Comment = "Comment",
                IsActive = true
            };

            await Assert.ThrowsAsync<KudosException>(async () => await _kudosService.AddKudosLogAsync(kudosLog));
        }

        //User can send limited amount of kudos per month, so this test
        //checks if validation for monthly sending kudos works properly.
        [Test]
        public async Task Should_Return_If_User_Has_No_Available_Monthly_Kudos()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 2,
                UserId = "testUserId5",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4", "testUserId" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await Assert.ThrowsAsync<KudosException>(async () => await _kudosService.AddKudosLogAsync(kudosLog));
        }

        //Checks if kudos logs has been saved for kudos add operation.
        [Test]
        public async Task Should_Return_If_Kudos_Logs_Has_Not_Been_Saved_3()
        {
            var kudosLog = new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 3,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3", "testUserId4" },
                MultiplyBy = 2,
                Comment = "Comment",
                IsActive = true
            };

            await _kudosService.AddKudosLogAsync(kudosLog);
            _kudosLogsDbSet.Received(2).Add(Arg.Any<KudosLog>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        #endregion

        #region GetKudosStats

        [Test]
        public async Task Should_Return_Correctly_Summed_Kudos()
        {
            MockKudosLogsForStats();
            var actual = (await _kudosService.GetKudosStatsAsync(3, 10, 2)).ToList();
            Assert.That(actual[0].Name, Is.EqualTo("User 1"));
            Assert.That(actual[0].KudosAmount, Is.EqualTo(274.4));
            Assert.That(actual[1].Name, Is.EqualTo("User 3"));
            Assert.That(actual[1].KudosAmount, Is.EqualTo(34));
            Assert.That(actual[2].Name, Is.EqualTo("User 2"));
            Assert.That(actual[2].KudosAmount, Is.EqualTo(20));
            Assert.That(actual[3].Name, Is.EqualTo("User 4"));
            Assert.That(actual[3].KudosAmount, Is.EqualTo(10));
        }

        [Test]
        public async Task Should_Return_Employee_Id_And_Picture_With_Kudos_Stats()
        {
            MockKudosLogsForStats();

            var actual = (await _kudosService.GetKudosStatsAsync(3, 10, 2)).ToList();

            Assert.That(actual[0].Id, Is.EqualTo("User1"));
            Assert.That(actual[0].PictureId, Is.EqualTo("user1.jpg"));
            Assert.That(actual[1].Id, Is.EqualTo("User3"));
            Assert.That(actual[1].PictureId, Is.Null);
        }

        [Test]
        public async Task Should_Not_Let_A_Missing_Employee_Take_A_Leaderboard_Slot()
        {
            // User 1 tops the board but no longer resolves, so the top three must be the next
            // three live employees rather than two rows plus a silent gap.
            MockKudosLogsForStats();
            _usersDbSet.SetDbSetDataForAsync(MockStatsUsers().Where(user => user.Id != "User1").AsQueryable());

            var actual = (await _kudosService.GetKudosStatsAsync(3, 3, 2)).ToList();

            Assert.That(actual.Select(stat => stat.Name), Does.Not.Contain("User 1"));
            Assert.That(actual, Has.Count.EqualTo(3), "a deleted employee must not shorten the widget");
            Assert.That(actual.Select(stat => stat.Name), Is.EqualTo(new[] { "User 3", "User 2", "User 4" }));
        }

        [Test]
        public async Task Should_Return_Both_Widget_Tabs_Each_Sorted_By_Amount()
        {
            MockKudosLogsForStats();

            var actual = await _kudosService.GetKudosWidgetStatsAsync(3, 10, 3, 2, 2);

            var tabOne = actual.TabOne.ToList();
            var tabTwo = actual.TabTwo.ToList();

            Assert.That(tabOne.Select(stat => stat.Name), Is.EqualTo(new[] { "User 1", "User 3", "User 2", "User 4" }));
            Assert.That(tabOne.Select(stat => stat.KudosAmount), Is.EqualTo(new[] { 274.4m, 34m, 20m, 10m }));

            Assert.That(tabTwo, Has.Count.EqualTo(2), "the second tab must honour its own row limit");
            Assert.That(tabTwo.Select(stat => stat.Name), Is.EqualTo(new[] { "User 1", "User 3" }));
            Assert.That(tabTwo[0].Id, Is.EqualTo("User1"));
            Assert.That(tabTwo[0].PictureId, Is.EqualTo("user1.jpg"));
        }

        #endregion

        #region HasPendingKudos

        [Test]
        public async Task HasPendingKudos_Should_Return_True()
        {
            MockKudosLogsForStats();
            var actual = await _kudosService.HasPendingKudosAsync("User1");
            Assert.That(actual, Is.EqualTo(true));
        }

        [Test]
        public async Task HasPendingKudos_Should_Return_False()
        {
            MockKudosLogsForStats();
            var actual = await _kudosService.HasPendingKudosAsync("User2");
            Assert.That(actual, Is.EqualTo(false));
        }

        #endregion

        #region GetKudosTypeSend

        [Test]
        public async Task GetKudosTypeSend_FromKudosTypes_ReturnsOnlySendType()
        {
            var userAndOrg = new UserAndOrganizationDto
            {
                UserId = "testUserId2"
            };

            var result = await _kudosService.GetSendKudosTypeAsync(userAndOrg);

            Assert.That(KudosTypeEnum.Send, Is.EqualTo(result.Type));
        }

        #endregion

        #region RemoveKudosType

        [Test]
        public async Task RemoveKudosType_WhenValid_RemovesTypeFromPresets()
        {
            // Arrange
            const int id = 1;

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "Id"
            };

            _kudosTypesDbSet.SetDbSetDataForAsync(new List<KudosType>
            {
                new()
                {
                    Id = id,
                    Name = "Test"
                }
            });

            // Act
            await _kudosService.RemoveKudosTypeAsync(id, userOrg);

            // Assert
            await _filterPresetService
                .Received(1)
                .RemoveDeletedTypeFromPresetsAsync(Arg.Is(id.ToString()), Arg.Is(FilterType.Kudos), Arg.Is(0));
        }

        #endregion

        #region CreateKudosType

        [Test]
        public async Task CreateKudosType_WhenNameAlreadyExists_ThrowsValidationException()
        {
            var dto = new NewKudosTypeDto
            {
                Name = "anythingelse",
                Multiplier = 5,
                UserId = "testUserId2",
                OrganizationId = 2
            };

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _kudosService.CreateKudosTypeAsync(dto));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.KudosTypeNameAlreadyExists));
            _kudosTypesDbSet.DidNotReceiveWithAnyArgs().Add(default);
        }

        [Test]
        public async Task CreateKudosType_WhenNameIsUnique_AddsType()
        {
            var dto = new NewKudosTypeDto
            {
                Name = "BrandNewType",
                Multiplier = 5,
                UserId = "testUserId2",
                OrganizationId = 2
            };

            await _kudosService.CreateKudosTypeAsync(dto);

            _kudosTypesDbSet.Received(1).Add(Arg.Is<KudosType>(type => type.Name == dto.Name));
            await _uow.Received(1).SaveChangesAsync(dto.UserId);
        }

        #endregion

        #region UpdateKudosType

        [Test]
        public async Task UpdateKudosType_WhenNameBelongsToAnotherType_ThrowsValidationException()
        {
            var dto = new KudosTypeDto
            {
                Id = 3,
                Name = "Active",
                Value = 2,
                UserId = "testUserId2",
                OrganizationId = 2
            };

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _kudosService.UpdateKudosTypeAsync(dto));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.KudosTypeNameAlreadyExists));
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<string>());
        }

        [Test]
        public async Task UpdateKudosType_WhenNameBelongsToSameType_UpdatesType()
        {
            var dto = new KudosTypeDto
            {
                Id = 3,
                Name = "AnythingElse",
                Value = 7,
                Description = "Updated description",
                IsActive = true,
                UserId = "testUserId2",
                OrganizationId = 2
            };

            await _kudosService.UpdateKudosTypeAsync(dto);

            var updatedType = ((IQueryable<KudosType>)_kudosTypesDbSet).First(type => type.Id == dto.Id);

            Assert.That(updatedType.Value, Is.EqualTo(dto.Value));
            Assert.That(updatedType.Description, Is.EqualTo(dto.Description));
            await _uow.Received(1).SaveChangesAsync(dto.UserId);
        }

        [Test]
        public async Task UpdateKudosType_WhenValueHasCents_ThrowsValidationException()
        {
            var dto = new KudosTypeDto
            {
                Id = 3,
                Name = "AnythingElse",
                Value = 2.5m,
                UserId = "testUserId2",
                OrganizationId = 2
            };

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _kudosService.UpdateKudosTypeAsync(dto));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.KudosTypeValueNotWhole));
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<string>());
        }

        #endregion

        #region MockData

        private static void MockRoleService(IRoleService roleService)
        {
            var newRoleId = Guid.NewGuid().ToString();
            roleService.GetRoleIdByNameAsync(Roles.NewUser, Arg.Any<CancellationToken>()).Returns(newRoleId);
            roleService.ExcludeUsersWithRole(newRoleId).ReturnsForAnyArgs(x => true);
        }

        private static IPermissionService MockPermissionService()
        {
            var permissionService = Substitute.For<IPermissionService>();

            permissionService.UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "testUserId"), Arg.Any<string>()).Returns(false);
            permissionService.UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "testUserId2"), Arg.Any<string>()).Returns(true);
            return permissionService;
        }

        private static IKudosServiceValidator MockServiceValidator()
        {
            var kudosServiceValidation = Substitute.For<IKudosServiceValidator>();
            kudosServiceValidation
                .When(x => x.ValidateKudosMinusPermission(false))
                .Do(_ => throw new KudosException(""));

            kudosServiceValidation
                .When(x => x.ValidateUserAvailableKudos(4, 6))
                .Do(_ => throw new KudosException(""));

            kudosServiceValidation
                .When(x => x.ValidateUserAvailableKudosToSendPerMonth(2, 0))
                .Do(_ => throw new KudosException(""));

            kudosServiceValidation
                .When(x => x.ValidateSendingToSameUserAsReceiving("testUserId2", "testUserId2"))
                .Do(_ => throw new KudosException(""));

            return kudosServiceValidation;
        }

        private void MockFindMethod()
        {
            _organizationDbSet.FindAsync(2).Returns(MockOrganization().FirstOrDefault(x => x.Id == 2));

            _kudosTypesDbSet.FindAsync(1).Returns(MockKudosTypes().FirstOrDefault(x => x.Id == 1));
            _kudosTypesDbSet.FindAsync(2).Returns(MockKudosTypes().FirstOrDefault(x => x.Id == 2));
            _kudosTypesDbSet.FindAsync(3).Returns(MockKudosTypes().FirstOrDefault(x => x.Id == 3));
            _kudosTypesDbSet.FindAsync(5).Returns(MockKudosTypes().FirstOrDefault(x => x.Id == 5));

            _usersDbSet.FindAsync("testUserId").Returns(MockUsers().FirstOrDefault(x => x.Id == "testUserId"));
            _usersDbSet.FindAsync("testUserId2").Returns(MockUsers().FirstOrDefault(x => x.Id == "testUserId2"));
            _usersDbSet.FindAsync("testUserId3").Returns(MockUsers().FirstOrDefault(x => x.Id == "testUserId3"));
            _usersDbSet.FindAsync("testUserId4").Returns(MockUsers().FirstOrDefault(x => x.Id == "testUserId4"));
            _usersDbSet.FindAsync("testUserId5").Returns(MockUsers().FirstOrDefault(x => x.Id == "testUserId5"));
            _usersDbSet.FindAsync("CreatedUserId").Returns(MockUsers().FirstOrDefault(x => x.Id == "CreatedUserId"));
        }

        private IQueryable<Organization> MockOrganization()
        {
            return new List<Organization>
            {
                new()
                {
                    ShortName = "Visma",
                    Id = 2
                }
            }.AsQueryable();
        }

        private IQueryable<ApplicationUser> MockUsers()
        {
            return new List<ApplicationUser>
            {
                new()
                {
                    Id = "testUserId",
                    FirstName = "name",
                    LastName = "surname",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US" }
                },
                new()
                {
                    Id = "testUserId2",
                    FirstName = "second",
                    LastName = "user",
                    PictureId = "second.jpg",
                    TotalKudos = 4,
                    SpentKudos = 0,
                    RemainingKudos = 4,
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US" }
                },
                new()
                {
                    Id = "testUserId3",
                    TotalKudos = 10,
                    SpentKudos = 2,
                    RemainingKudos = 8,
                    OrganizationId = 2,
                    Settings = new UserSettings()
                },
                new()
                {
                    Id = "testUserId4",
                    TotalKudos = 2,
                    SpentKudos = 0,
                    RemainingKudos = 2,
                    OrganizationId = 2,
                    Settings = new UserSettings()
                },
                new()
                {
                    Id = "testUserId5",
                    TotalKudos = 12,
                    SpentKudos = 2,
                    RemainingKudos = 10,
                    OrganizationId = 2,
                    Settings = new UserSettings()
                },
                new()
                {
                    Id = "CreatedUserId",
                    OrganizationId = 2,
                    Settings = new UserSettings()
                }
            }.AsQueryable();
        }

        private IQueryable<KudosType> MockKudosTypes()
        {
            return new List<KudosType>
            {
                new()
                {
                    Id = 1,
                    Name = "Minus",
                    Value = 1,
                    Type = KudosTypeEnum.Minus,
                    IsActive = true
                },
                new()
                {
                    Id = 2,
                    Name = "Send",
                    Value = 1,
                    Type = KudosTypeEnum.Send,
                    IsActive = true
                },
                new()
                {
                    Id = 3,
                    Name = "AnythingElse",
                    Value = 2,
                    Type = KudosTypeEnum.Ordinary,
                    IsActive = true
                },
                new()
                {
                    Id = 4,
                    Name = "Other",
                    Value = 3,
                    Type = KudosTypeEnum.Other
                },
                new()
                {
                    Id = 5,
                    Name = "Active",
                    Value = 1,
                    Type = KudosTypeEnum.Ordinary,
                    IsActive = true
                }
            }.AsQueryable();
        }

        private IQueryable<KudosLog> MockKudosLogs()
        {
            var kudosAvailableToSendPerMonth = _settings.KudosAvailableToSendPerMonth ?? BusinessLayerConstants.DefaultKudosAvailableToSendPerMonth;
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    Status = KudosStatus.Pending,
                    Id = 1,
                    EmployeeId = "testUserId",
                    Employee = new ApplicationUser
                    {
                        Id = "testUserId",
                        FirstName = "name",
                        LastName = "surname"
                    },
                    KudosTypeName = "Type1",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 2,
                    CreatedBy = "testUserId"
                },
                new()
                {
                    Status = KudosStatus.Pending,
                    Id = 2,
                    EmployeeId = "testUserId",
                    Employee = new ApplicationUser
                    {
                        Id = "testUserId",
                        FirstName = "name",
                        LastName = "surname"
                    },
                    KudosTypeName = "Type1",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 2,
                    CreatedBy = "testUserId"
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 3,
                    EmployeeId = "testUserId",
                    Employee = new ApplicationUser
                    {
                        Id = "testUserId",
                        FirstName = "name",
                        LastName = "surname"
                    },
                    KudosTypeName = "Type2",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 2,
                    CreatedBy = "testUserId",
                    Points = 0,
                    Comments = "Hello",
                    SentToId = "testUserId2"
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 4,
                    EmployeeId = "testUserId3",
                    KudosTypeName = "Send",
                    KudosSystemType = KudosTypeEnum.Send,
                    Employee = new ApplicationUser
                    {
                        Id = "testUserId",
                        FirstName = "name",
                        LastName = "surname"
                    },
                    OrganizationId = 2,
                    CreatedBy = "testUserId5",
                    MultiplyBy = kudosAvailableToSendPerMonth - 2,
                    Created = DateTime.UtcNow,
                    Points = kudosAvailableToSendPerMonth - 2,
                    Comments = "Hello"
                }
            };
            return kudosLogs.AsQueryable();
        }

        private void MockKudosLogsForOrganizationTest()
        {
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    Id = 1,
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    Employee = new ApplicationUser
                    {
                        Id = "UserId",
                        FirstName = "Name",
                        LastName = "Surname"
                    },
                    EmployeeId = "UserId",
                    OrganizationId = 2,
                    Comments = "Comment1",
                    MultiplyBy = 1,
                    Points = 2,
                    CreatedBy = "CreatedUserId",
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new()
                {
                    Id = 2,
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    Employee = new ApplicationUser
                    {
                        Id = "UserId",
                        FirstName = "Name",
                        LastName = "Surname"
                    },
                    EmployeeId = "UserId",
                    OrganizationId = 1,
                    Comments = "Comment2",
                    MultiplyBy = 1,
                    Points = 2,
                    CreatedBy = "CreatedUserId",
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                }
            };

            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "CreatedUserId"
                }
            };

            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private void MockKudosLogsForPieChart()
        {
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    EmployeeId = "UserId",
                    OrganizationId = 2,
                    MultiplyBy = 1,
                    Points = 2,
                    Status = KudosStatus.Approved
                },
                new()
                {
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    EmployeeId = "UserId",
                    OrganizationId = 1,
                    Points = 3,
                    Status = KudosStatus.Approved
                },
                new()
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    EmployeeId = "UserId",
                    OrganizationId = 2,
                    Points = 10,
                    Status = KudosStatus.Approved
                }
            };
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private void MockMinusLogsWithOneHiddenComment()
        {
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    Id = 1,
                    EmployeeId = "testUserId",
                    Comments = "Secret purchase",
                    IsCommentHidden = true,
                    KudosTypeName = "Minus",
                    KudosSystemType = KudosTypeEnum.Minus,
                    OrganizationId = 2,
                    Status = KudosStatus.Approved,
                    CreatedBy = "testUserId2"
                },
                new()
                {
                    Id = 2,
                    EmployeeId = "testUserId",
                    Comments = "Public purchase",
                    KudosTypeName = "Minus",
                    KudosSystemType = KudosTypeEnum.Minus,
                    OrganizationId = 2,
                    Status = KudosStatus.Approved,
                    CreatedBy = "testUserId2"
                }
            };

            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private void MockServiceRequests(params ServiceRequest[] serviceRequests)
        {
            _serviceRequestsDbSet.SetDbSetDataForAsync(serviceRequests.AsQueryable());
        }

        private static AddKudosLogDto MinusDeduction(int? serviceRequestId)
        {
            return new AddKudosLogDto
            {
                OrganizationId = 2,
                PointsTypeId = 1,
                UserId = "testUserId2",
                ReceivingUserIds = new List<string> { "testUserId3" },
                MultiplyBy = 5,
                Comment = "Sewing machine",
                IsActive = true,
                ServiceRequestId = serviceRequestId
            };
        }

        private void MockKudosLogsForApprovedList()
        {
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    EmployeeId = "UserId",
                    Comments = "Comment1",
                    OrganizationId = 2,
                    MultiplyBy = 1,
                    Points = 2,
                    Status = KudosStatus.Approved,
                    CreatedBy = "CreatedUserId"
                },
                new()
                {
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    EmployeeId = "UserId",
                    Comments = "Comment2",
                    OrganizationId = 1,
                    Points = 3,
                    Status = KudosStatus.Approved,
                    CreatedBy = "CreatedUserId"
                },
                new()
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    EmployeeId = "UserId",
                    Comments = "Comment3",
                    OrganizationId = 2,
                    Points = 10,
                    Status = KudosStatus.Approved,
                    CreatedBy = "CreatedUserId"
                }
            };

            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "CreatedUserId"
                }
            };

            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private void MockKudosLogsForUpdate()
        {
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    Id = 1,
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    Employee = new ApplicationUser
                    {
                        Id = "UserId",
                        FirstName = "Name",
                        LastName = "Surname",
                        EmploymentDate = DateTime.UtcNow.AddDays(-1)
                    },
                    EmployeeId = "UserId",
                    OrganizationId = 2,
                    Comments = "Comment1",
                    MultiplyBy = 1,
                    Points = 2,
                    Status = KudosStatus.Pending,
                    Created = DateTime.UtcNow,
                    CreatedBy = "CreatedUserId"
                }
            };

            var organizations = new List<Organization>
            {
                new()
                {
                    Id = 2,
                    ShortName = "VismaShortName"
                }
            };

            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "CreatedUserId",
                    FirstName = "Name",
                    LastName = "Surname",
                    TotalKudos = 0,
                    RemainingKudos = 0
                }
            };

            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());
            _organizationDbSet.SetDbSetDataForAsync(organizations.AsQueryable());
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private void MockKudosLogsForStats()
        {
            // User1 has 274.4 Kudos
            // User2 has 20
            // USer3 has 33
            var kudosLogs = new List<KudosLog>
            {
                new()
                {
                    // +2
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    MultiplyBy = 2,
                    Points = 2,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new()
                {
                    // +30
                    KudosTypeName = "Type1",
                    KudosTypeValue = 1,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    Points = 30,
                    MultiplyBy = 30,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new()
                {
                    // 0 (OrgID = 2)
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    Points = 0,
                    MultiplyBy = 0,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new()
                {
                    // 0 (KudosType = Minus)
                    KudosTypeName = "Minus",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Minus,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    Points = 10,
                    MultiplyBy = 5,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new() // 0 (Status = Pending)
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    Points = 10.1M,
                    MultiplyBy = 24,
                    Status = KudosStatus.Pending,
                    Created = DateTime.UtcNow
                },
                new() // +242.4
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User1",
                        FirstName = "User",
                        LastName = "1",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User1",
                    OrganizationId = 2,
                    Points = 242.4M,
                    MultiplyBy = 121,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },

                // User2
                new() // +20
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User2",
                        FirstName = "User",
                        LastName = "2",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User2",
                    OrganizationId = 2,
                    Points = 20,
                    MultiplyBy = 10,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },
                new() // 0 (OrgID = 1)
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User2",
                        FirstName = "User",
                        LastName = "2",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User2",
                    OrganizationId = 1,
                    Points = 10,
                    MultiplyBy = 2,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },

                // User3
                new() // +34
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User3",
                        FirstName = "User",
                        LastName = "3",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User3",
                    OrganizationId = 2,
                    Points = 34,
                    MultiplyBy = 17,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow
                },

                // User 4 - to test DateTime dimension.
                new() // 0 (DateTime out of range)
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User4",
                        FirstName = "User",
                        LastName = "4",
                        EmploymentDate = DateTime.UtcNow
                    },
                    EmployeeId = "User4",
                    OrganizationId = 2,
                    Points = 300,
                    MultiplyBy = 150,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow.AddMonths(-4)
                },
                new() // +10
                {
                    KudosTypeName = "Type2",
                    KudosTypeValue = 2,
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    Employee = new ApplicationUser
                    {
                        Id = "User4",
                        FirstName = "User",
                        LastName = "4",
                        EmploymentDate = DateTime.UtcNow.AddMonths(-2)
                    },
                    EmployeeId = "User4",
                    OrganizationId = 2,
                    Points = 10,
                    MultiplyBy = 5,
                    Status = KudosStatus.Approved,
                    Created = DateTime.UtcNow.AddMonths(-2)
                }
            };

            var users = MockStatsUsers();
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        private static List<ApplicationUser> MockStatsUsers()
        {
            return new List<ApplicationUser>
            {
                new()
                {
                    Id = "User1",
                    FirstName = "User",
                    LastName = "1",
                    PictureId = "user1.jpg",
                    EmploymentDate = DateTime.UtcNow
                },
                new()
                {
                    Id = "User2",
                    FirstName = "User",
                    LastName = "2",
                    EmploymentDate = DateTime.UtcNow
                },
                new()
                {
                    Id = "User3",
                    FirstName = "User",
                    LastName = "3",
                    EmploymentDate = DateTime.UtcNow
                },
                new()
                {
                    Id = "User4",
                    FirstName = "User",
                    LastName = "4",
                    EmploymentDate = DateTime.UtcNow
                }
            };
        }

        private void MockKudosLogsForProfileUpdate()
        {
            var kudosLogs = new List<KudosLog>
            {
                //should ingore pending
                new()
                {
                    Status = KudosStatus.Pending,
                    Id = 1,
                    EmployeeId = "Id",
                    KudosTypeName = "Type1",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow,
                    CreatedBy = "testUserId"
                },

                //should ingore organizationId
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 2,
                    EmployeeId = "Id",
                    KudosTypeName = "Type1",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 2,
                    Created = DateTime.UtcNow,
                    Points = 1
                },

                //Should ignore because of employment date
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 3,
                    EmployeeId = "Id",
                    KudosTypeName = "Type2",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    KudosTypeValue = 2,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow.AddDays(-11),
                    Points = 1
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 4,
                    EmployeeId = "Id",
                    KudosTypeName = "Type2",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow,
                    Points = 10
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 5,
                    EmployeeId = "Id",
                    KudosTypeName = "Type2",
                    KudosSystemType = KudosTypeEnum.Ordinary,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow,
                    Points = 1
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 6,
                    EmployeeId = "Id",
                    KudosTypeName = "Minus",
                    KudosSystemType = KudosTypeEnum.Minus,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow,
                    Points = 1
                },
                new()
                {
                    Status = KudosStatus.Approved,
                    Id = 6,
                    EmployeeId = "Id",
                    KudosTypeName = "Other",
                    KudosSystemType = KudosTypeEnum.Other,
                    OrganizationId = 1,
                    Created = DateTime.UtcNow,
                    Points = 1,
                    KudosBasketId = 1
                }
            };
            _kudosLogsDbSet.SetDbSetDataForAsync(kudosLogs.AsQueryable());
        }

        #endregion
    }
}
