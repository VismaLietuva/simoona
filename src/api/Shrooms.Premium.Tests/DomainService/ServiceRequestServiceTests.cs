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
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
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

            _permissionService = Substitute.For<IPermissionService>();
            var asyncRunner = Substitute.For<IAsyncRunner>();
            _serviceRequestService = new ServiceRequestService(_uow, _permissionService, asyncRunner);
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