using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Domain.Services.Email.ServiceRequest;

namespace Shrooms.Premium.Domain.Services.ServiceRequests
{
    public class ServiceRequestService : IServiceRequestService
    {
        private const string ServiceRequestStatusDone = "Done";
        private const string ServiceRequestStatusCancelled = "Cancelled";
        private const string ServiceRequestCategoryKudos = "Kudos";
        private const string ServiceRequestCategoryAdditionalHardware = BusinessLayerConstants.AdditionalHardwareServiceCategory;

        // The statuses of a request that is still being worked on. A category can only be
        // deleted once nothing is under it in one of these; requests in any other status
        // (Done, Cancelled, Purchased) are historical and keep the deleted category name
        // for display only.
        private static readonly string[] PendingServiceRequestStatuses = ServiceRequestConstants.PendingStatuses;

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<ServiceRequest> _serviceRequestsDbSet;
        private readonly DbSet<ServiceRequestComment> _serviceRequestCommentsDbSet;
        private readonly DbSet<ServiceRequestCategory> _serviceRequestCategoryDbSet;
        private readonly DbSet<ServiceRequestPriority> _serviceRequestPriorityDbSet;
        private readonly DbSet<ServiceRequestStatus> _serviceRequestStatusDbSet;
        private readonly DbSet<ApplicationUser> _userDbSet;
        private readonly IPermissionService _permissionService;
        private readonly IAsyncRunner _asyncRunner;

        public ServiceRequestService(IUnitOfWork2 uow, IPermissionService permissionService, IAsyncRunner asyncRunner)
        {
            _uow = uow;
            _serviceRequestsDbSet = _uow.GetDbSet<ServiceRequest>();
            _serviceRequestCommentsDbSet = _uow.GetDbSet<ServiceRequestComment>();
            _serviceRequestCategoryDbSet = _uow.GetDbSet<ServiceRequestCategory>();
            _serviceRequestPriorityDbSet = _uow.GetDbSet<ServiceRequestPriority>();
            _serviceRequestStatusDbSet = _uow.GetDbSet<ServiceRequestStatus>();
            _userDbSet = _uow.GetDbSet<ApplicationUser>();
            _permissionService = permissionService;
            _asyncRunner = asyncRunner;
        }

        public async Task CreateNewServiceRequestAsync(ServiceRequestDto newServiceRequestDto, UserAndOrganizationDto userAndOrganizationDto)
        {
            await ValidateServiceRequestForCreateAsync(newServiceRequestDto);

            var serviceRequestStatusId = await _serviceRequestStatusDbSet
                    .Where(x => x.Title.Equals("Open"))
                    .Select(x => x.Id)
                    .FirstAsync();

            var serviceRequestCategory = await _serviceRequestCategoryDbSet
                .FirstOrDefaultAsync(x => x.Id == newServiceRequestDto.ServiceRequestCategoryId);

            if (serviceRequestCategory == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request category does not exist");
            }

            var timestamp = DateTime.UtcNow;

            var serviceRequest = new ServiceRequest
            {
                Description = newServiceRequestDto.Description,
                Title = newServiceRequestDto.Title,
                CreatedBy = userAndOrganizationDto.UserId,
                ModifiedBy = userAndOrganizationDto.UserId,
                EmployeeId = userAndOrganizationDto.UserId,
                KudosAmmount = newServiceRequestDto.KudosAmmount,
                KudosShopItemId = newServiceRequestDto.KudosShopItemId,
                OrganizationId = userAndOrganizationDto.OrganizationId,
                CategoryName = serviceRequestCategory.Name,
                StatusId = serviceRequestStatusId,
                PriorityId = newServiceRequestDto.PriorityId,
                Created = timestamp,
                Modified = timestamp,
                PictureId = newServiceRequestDto.PictureId,
                IsKudosCommentHidden = serviceRequestCategory.Name == ServiceRequestCategoryKudos && newServiceRequestDto.IsKudosCommentHidden == true
            };

            _serviceRequestsDbSet.Add(serviceRequest);

            await _uow.SaveChangesAsync(false);

            var srqDto = new CreatedServiceRequestDto { ServiceRequestId = serviceRequest.Id };

            _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyAboutNewServiceRequestAsync(srqDto), _uow.ConnectionName);
        }

        public async Task MoveRequestToDoneAsync(int requestId, UserAndOrganizationDto userAndOrganizationDto)
        {
            var serviceRequest = await _serviceRequestsDbSet
                .Include(x => x.Status)
                .FirstOrDefaultAsync(x => x.Id == requestId && x.OrganizationId == userAndOrganizationDto.OrganizationId);

            var doneStatus = await _serviceRequestStatusDbSet.SingleAsync(s => s.Title == "Done");

            if (serviceRequest == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request does not exist");
            }

            var isServiceRequestAdmin = await _permissionService.UserHasPermissionAsync(userAndOrganizationDto, AdministrationPermissions.ServiceRequest);
            var isServiceRequestCategoryAssignee = (await GetCategoryAssigneesAsync(serviceRequest.CategoryName)).Contains(userAndOrganizationDto.UserId);

            if ((!isServiceRequestAdmin && !isServiceRequestCategoryAssignee) || serviceRequest.StatusId == doneStatus.Id)
            {
                throw new UnauthorizedAccessException();
            }

            serviceRequest.Status = doneStatus;

            await _uow.SaveChangesAsync(false);

            var statusDto = new UpdatedServiceRequestDto { ServiceRequestId = requestId, NewStatusId = serviceRequest.StatusId };
            _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyAboutServiceRequestStatusUpdateAsync(statusDto, userAndOrganizationDto), _uow.ConnectionName);
        }

        public async Task UpdateServiceRequestAsync(ServiceRequestDto serviceRequestDto, UserAndOrganizationDto userAndOrganizationDto)
        {
            var serviceRequest = await _serviceRequestsDbSet
                .Include(x => x.Status)
                .FirstOrDefaultAsync(x => x.Id == serviceRequestDto.Id && x.OrganizationId == userAndOrganizationDto.OrganizationId);

            if (serviceRequest == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request does not exist");
            }

            if (serviceRequest.Status.Title == ServiceRequestStatusDone && serviceRequest.CategoryName == ServiceRequestCategoryKudos)
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestIsClosed, "Kudos request status is done");
            }

            await ValidateServiceRequestForCreateAsync(serviceRequestDto);
            var newStatus = await GetStatusForUpdateAsync(serviceRequestDto);

            // A request whose type was deleted after it was closed has no live category to post
            // back, so the UIs send 0 - meaning "keep the historical type name".
            var keepsHistoricalCategory = serviceRequestDto.ServiceRequestCategoryId == 0;

            var serviceRequestCategory = keepsHistoricalCategory
                ? null
                : await _serviceRequestCategoryDbSet.FirstOrDefaultAsync(x => x.Id == serviceRequestDto.ServiceRequestCategoryId);

            if (!keepsHistoricalCategory && serviceRequestCategory == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request category does not exist");
            }

            var newCategoryName = serviceRequestCategory?.Name ?? serviceRequest.CategoryName;

            var isServiceRequestAdmin = await _permissionService.UserHasPermissionAsync(userAndOrganizationDto, AdministrationPermissions.ServiceRequest);
            var isServiceRequestCreator = serviceRequest.EmployeeId == userAndOrganizationDto.UserId;
            var isServiceRequestCategoryAssignee = (await GetCategoryAssigneesAsync(serviceRequest.CategoryName)).Contains(userAndOrganizationDto.UserId);

            var statusHasBeenChanged = serviceRequest.StatusId != serviceRequestDto.StatusId && isServiceRequestAdmin;
            var rejectionIsCleared = (isServiceRequestAdmin || isServiceRequestCategoryAssignee) &&
                serviceRequest.CoachDecision == ServiceRequestCoachDecision.Rejected &&
                !PendingServiceRequestStatuses.Contains(serviceRequest.Status.Title) &&
                PendingServiceRequestStatuses.Contains(newStatus.Title);
            var isMovedIntoAdditionalHardware = (isServiceRequestAdmin || isServiceRequestCategoryAssignee) &&
                serviceRequest.CategoryName != ServiceRequestCategoryAdditionalHardware &&
                newCategoryName == ServiceRequestCategoryAdditionalHardware;

            if (!isServiceRequestAdmin && !isServiceRequestCreator && !isServiceRequestCategoryAssignee)
            {
                throw new UnauthorizedAccessException();
            }

            if ((isServiceRequestAdmin || isServiceRequestCategoryAssignee) &&
                serviceRequestDto.LoadedStatusId.HasValue &&
                serviceRequestDto.LoadedStatusId != serviceRequest.StatusId)
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestStatusHasChanged, "The request's status has changed since the page was opened. Refresh and try again");
            }

            if (serviceRequest.CategoryName == ServiceRequestCategoryKudos && newCategoryName != ServiceRequestCategoryKudos)
            {
                throw new ValidationException(ErrorCodes.InvalidCategoryChange, $"Cannot change from {ServiceRequestCategoryKudos} category to {newCategoryName}");
            }

            if (serviceRequest.CategoryName != ServiceRequestCategoryKudos && newCategoryName == ServiceRequestCategoryKudos)
            {
                throw new ValidationException(ErrorCodes.InvalidCategoryChange, $"Cannot change from {serviceRequest.CategoryName} category to {ServiceRequestCategoryKudos}");
            }

            if (isServiceRequestCreator && !isServiceRequestAdmin &&
                serviceRequest.CoachDecision == ServiceRequestCoachDecision.Approved &&
                (IsTextChanged(serviceRequest.Title, serviceRequestDto.Title) ||
                 IsTextChanged(serviceRequest.Description, serviceRequestDto.Description) ||
                 IsTextChanged(serviceRequest.PictureId, serviceRequestDto.PictureId) ||
                 serviceRequest.CategoryName != newCategoryName))
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestIsApprovedByCoach, "The requester cannot change the title, description, category or image after the coach approved the request");
            }

            if (isServiceRequestAdmin || isServiceRequestCategoryAssignee)
            {
                if (rejectionIsCleared)
                {
                    serviceRequest.CoachDecision = null;
                    serviceRequest.CoachDecisionById = null;
                    serviceRequest.CoachDecisionAt = null;
                }

                serviceRequest.Title = serviceRequestDto.Title;
                serviceRequest.StatusId = serviceRequestDto.StatusId;
                serviceRequest.CategoryName = newCategoryName;
                serviceRequest.KudosAmmount = serviceRequest.KudosShopItemId == null ? serviceRequestDto.KudosAmmount : serviceRequest.KudosAmmount;
            }

            serviceRequest.PriorityId = serviceRequestDto.PriorityId;
            serviceRequest.Description = serviceRequestDto.Description;
            serviceRequest.PictureId = serviceRequestDto.PictureId;

            if (isServiceRequestCreator && serviceRequest.CategoryName == ServiceRequestCategoryKudos && serviceRequestDto.IsKudosCommentHidden.HasValue)
            {
                serviceRequest.IsKudosCommentHidden = serviceRequestDto.IsKudosCommentHidden.Value;
            }

            serviceRequest.UpdateMetadata(userAndOrganizationDto.UserId);

            await _uow.SaveChangesAsync(false);

            var coachIsNeeded = rejectionIsCleared ||
                (isMovedIntoAdditionalHardware && serviceRequest.CoachDecision == null && PendingServiceRequestStatuses.Contains(newStatus.Title));

            if (coachIsNeeded)
            {
                var requestId = serviceRequest.Id;
                var changedById = userAndOrganizationDto.UserId;
                _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyCoachAboutNeededApprovalAsync(requestId, changedById), _uow.ConnectionName);
            }

            if (!statusHasBeenChanged)
            {
                return;
            }

            var statusDto = new UpdatedServiceRequestDto
            {
                ServiceRequestId = serviceRequestDto.Id,
                NewStatusId = serviceRequest.StatusId
            };

            _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyAboutServiceRequestStatusUpdateAsync(statusDto, userAndOrganizationDto), _uow.ConnectionName);
        }

        public async Task CreateCommentAsync(ServiceRequestCommentDto comment, UserAndOrganizationDto userAndOrganizationDto)
        {
            var serviceRequest = await _serviceRequestsDbSet
                    .SingleOrDefaultAsync(x => x.Id == comment.ServiceRequestId && x.OrganizationId == userAndOrganizationDto.OrganizationId);

            if (serviceRequest == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request does not exist");
            }

            // The same people who may read the request and its comments.
            var isServiceRequestAdmin = await _permissionService.UserHasPermissionAsync(userAndOrganizationDto, AdministrationPermissions.ServiceRequest);
            var isServiceRequestCreator = serviceRequest.EmployeeId == userAndOrganizationDto.UserId;

            if (!isServiceRequestAdmin &&
                !isServiceRequestCreator &&
                !(await GetCategoryAssigneesAsync(serviceRequest.CategoryName)).Contains(userAndOrganizationDto.UserId) &&
                !await IsRequesterCoachAsync(serviceRequest.Id, userAndOrganizationDto.UserId))
            {
                throw new UnauthorizedAccessException();
            }

            var timestamp = DateTime.UtcNow;

            var serviceRequestComment = new ServiceRequestComment
            {
                Content = comment.Content,
                EmployeeId = userAndOrganizationDto.UserId,
                OrganizationId = userAndOrganizationDto.OrganizationId,
                ServiceRequest = serviceRequest,
                CreatedBy = userAndOrganizationDto.UserId,
                ModifiedBy = userAndOrganizationDto.UserId,
                Modified = timestamp,
                Created = timestamp
            };

            _serviceRequestCommentsDbSet.Add(serviceRequestComment);
            await _uow.SaveChangesAsync(false);

            var createdComment = new ServiceRequestCreatedCommentDto
            {
                ServiceRequestId = comment.ServiceRequestId,
                CommentedEmployeeId = serviceRequestComment.EmployeeId,
                CommentContent = serviceRequestComment.Content
            };

            _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyAboutNewCommentAsync(createdComment), _uow.ConnectionName);
        }

        public async Task<int> GetTeamPendingCountAsync(UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default)
        {
            return await NeedingApprovalBy(userAndOrganizationDto).CountAsync(cancellationToken);
        }

        public async Task<int[]> GetIdsNeedingMyApprovalAsync(IEnumerable<int> requestIds, UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default)
        {
            var ids = requestIds.ToList();

            return await NeedingApprovalBy(userAndOrganizationDto)
                .Where(x => ids.Contains(x.Id))
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
        }

        public async Task<bool> CanDecideAsCoachAsync(int requestId, UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default)
        {
            return await NeedingApprovalBy(userAndOrganizationDto).AnyAsync(x => x.Id == requestId, cancellationToken);
        }

        public async Task SetCoachDecisionAsync(int requestId, ServiceRequestCoachDecision decision, UserAndOrganizationDto userAndOrganizationDto)
        {
            var serviceRequest = await _serviceRequestsDbSet
                .Include(x => x.Status)
                .FirstOrDefaultAsync(x => x.Id == requestId && x.OrganizationId == userAndOrganizationDto.OrganizationId);

            if (serviceRequest == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request does not exist");
            }

            if (!await IsRequesterCoachAsync(requestId, userAndOrganizationDto.UserId))
            {
                throw new UnauthorizedAccessException();
            }

            if (serviceRequest.CoachDecision == decision)
            {
                return;
            }

            if (serviceRequest.CoachDecision != null)
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestCoachDecisionIsFinal, "The coach decision is already saved and cannot be changed");
            }

            if (!PendingServiceRequestStatuses.Contains(serviceRequest.Status.Title))
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestIsClosed, "Service request is no longer pending");
            }

            if (decision == ServiceRequestCoachDecision.Rejected)
            {
                serviceRequest.Status = await _serviceRequestStatusDbSet.SingleAsync(x => x.Title == ServiceRequestStatusCancelled);
            }

            serviceRequest.CoachDecision = decision;
            serviceRequest.CoachDecisionById = userAndOrganizationDto.UserId;
            serviceRequest.CoachDecisionAt = DateTime.UtcNow;

            await _uow.SaveChangesAsync(false);

            var coachId = userAndOrganizationDto.UserId;
            _asyncRunner.Run<IServiceRequestNotificationService>(async notifier => await notifier.NotifyAboutCoachDecisionAsync(requestId, decision, coachId), _uow.ConnectionName);
        }

        private IQueryable<ServiceRequest> NeedingApprovalBy(UserAndOrganizationDto coach)
        {
            var coachId = coach.UserId;

            return _serviceRequestsDbSet.Where(x =>
                x.OrganizationId == coach.OrganizationId &&
                x.CategoryName == ServiceRequestCategoryAdditionalHardware &&
                x.Employee.ManagerId == coachId &&
                !x.Employee.IsDeleted &&
                x.CoachDecision == null &&
                PendingServiceRequestStatuses.Contains(x.Status.Title));
        }

        private static bool IsTextChanged(string stored, string posted)
        {
            return (stored ?? string.Empty).Trim() != (posted ?? string.Empty).Trim();
        }

        public async Task<IEnumerable<ServiceRequestCategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken = default)
        {
            var categories = await _serviceRequestCategoryDbSet
                .Include(x => x.Assignees)
                .Select(x => new ServiceRequestCategoryDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    IsNecessary = x.Name == ServiceRequestCategoryKudos || x.Name == ServiceRequestCategoryAdditionalHardware,
                    Assignees = x.Assignees.Select(u => new ApplicationUserMinimalDto
                    {
                        Id = u.Id,
                        FirstName = u.FirstName,
                        LastName = u.LastName,
                        PictureId = u.PictureId
                    })
                })
                .ToListAsync(cancellationToken);

            return categories;
        }

        public async Task CreateCategoryAsync(ServiceRequestCategoryDto category, string userId)
        {
            await ValidateCategoryNameAsync(category.Name);
            var assignees = category.Assignees.Select(x => x.Id).ToList();

            var serviceCategory = new ServiceRequestCategory
            {
                Name = category.Name,
                Assignees = _userDbSet.Where(u => assignees.Contains(u.Id)).ToList()
            };

            _serviceRequestCategoryDbSet.Add(serviceCategory);

            await _uow.SaveChangesAsync(userId);
        }

        public async Task<ServiceRequestCategoryDto> GetCategoryAsync(int categoryId)
        {
            var category = await _serviceRequestCategoryDbSet
                .Where(x => x.Id == categoryId)
                .Include(x => x.Assignees)
                .Select(x => new ServiceRequestCategoryDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    IsNecessary = x.Name == ServiceRequestCategoryKudos || x.Name == ServiceRequestCategoryAdditionalHardware,
                    Assignees = x.Assignees.Select(u => new ApplicationUserMinimalDto
                    {
                        Id = u.Id,
                        FirstName = u.FirstName,
                        LastName = u.LastName,
                        PictureId = u.PictureId
                    })
                })
                .FirstOrDefaultAsync();

            if (category == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request category does not exist");
            }

            return category;
        }

        public async Task EditCategoryAsync(ServiceRequestCategoryDto modelDto, string userId)
        {
            await ValidateCategoryNameAsync(modelDto.Name, modelDto.Id);
            var category = await _serviceRequestCategoryDbSet
                .Where(c => c.Id == modelDto.Id)
                .Include(x => x.Assignees)
                .FirstOrDefaultAsync();

            if (category == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request category does not exist");
            }

            if (category.Name != ServiceRequestCategoryKudos && category.Name != ServiceRequestCategoryAdditionalHardware)
            {
                category.Name = modelDto.Name;
            }

            var assigneeIds = modelDto.Assignees.Select(y => y.Id).ToList();
            category.Assignees = await _userDbSet.Where(x => assigneeIds.Contains(x.Id)).ToListAsync();

            await _uow.SaveChangesAsync(userId);
        }

        public async Task DeleteCategoryAsync(int categoryId, string userId)
        {
            var category = await _serviceRequestCategoryDbSet
                .Where(c => c.Id == categoryId && c.Name != ServiceRequestCategoryKudos && c.Name != ServiceRequestCategoryAdditionalHardware)
                .Include(x => x.Assignees)
                .FirstOrDefaultAsync();

            if (category == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request category does not exist");
            }

            var hasPendingRequests = await _serviceRequestsDbSet
                .AnyAsync(x => x.CategoryName == category.Name && PendingServiceRequestStatuses.Contains(x.Status.Title));

            if (hasPendingRequests)
            {
                throw new ValidationException(PremiumErrorCodes.ServiceRequestCategoryInUse, "Service request type is used by pending service requests");
            }

            _serviceRequestCategoryDbSet.Remove(category);
            await _uow.SaveChangesAsync(userId);
        }

        public async Task<int> GetPendingCountAsync(UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default)
        {
            var pending = _serviceRequestsDbSet
                .Where(x => x.OrganizationId == userAndOrganizationDto.OrganizationId && PendingServiceRequestStatuses.Contains(x.Status.Title));

            if (await _permissionService.UserHasPermissionAsync(userAndOrganizationDto, AdministrationPermissions.ServiceRequest, cancellationToken))
            {
                return await pending.CountAsync(cancellationToken);
            }

            // The rule the list applies: their own requests, the ones in categories they are
            // assigned to and their reports' Additional Hardware requests. The category names are read first on purpose. Checking the
            // assignment inside the count made SQL Server compare category names for every
            // request, which cost more than the list this replaces; with the names known, and
            // usually none, the count can go straight to the caller's own requests.
            var userId = userAndOrganizationDto.UserId;

            var assignedCategoryNames = await _serviceRequestCategoryDbSet
                .Where(category => category.Assignees.Any(assignee => assignee.Id == userId))
                .Select(category => category.Name)
                .ToListAsync(cancellationToken);

            return await pending
                .CountAsync(
                    x => x.EmployeeId == userId ||
                         assignedCategoryNames.Contains(x.CategoryName) ||
                         (x.CategoryName == ServiceRequestCategoryAdditionalHardware && x.Employee.ManagerId == userId),
                    cancellationToken);
        }

        private async Task<List<string>> GetCategoryAssigneesAsync(string categoryName)
        {
            var assignees = await _serviceRequestCategoryDbSet
                .Where(x => x.Name == categoryName)
                .Include(x => x.Assignees)
                .Select(x => x.Assignees)
                .FirstOrDefaultAsync();

            if (assignees == null)
            {
                return new List<string>();
            }

            return assignees.Select(x => x.Id).ToList();
        }

        private async Task<bool> IsRequesterCoachAsync(int serviceRequestId, string userId)
        {
            return await _serviceRequestsDbSet.AnyAsync(x =>
                x.Id == serviceRequestId &&
                x.CategoryName == ServiceRequestCategoryAdditionalHardware &&
                x.Employee.ManagerId == userId);
        }

        private async Task<ServiceRequestStatus> GetStatusForUpdateAsync(ServiceRequestDto serviceRequest)
        {
            var status = await _serviceRequestStatusDbSet.FirstOrDefaultAsync(x => x.Id == serviceRequest.StatusId);

            if (status == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request status does not exist");
            }

            return status;
        }

        private async Task ValidateServiceRequestForCreateAsync(ServiceRequestDto newServiceRequest)
        {
            var isServiceRequestPriorityIdCorrect = await _serviceRequestPriorityDbSet.AnyAsync(x => x.Id == newServiceRequest.PriorityId);

            if (!isServiceRequestPriorityIdCorrect)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Service request priority does not exist");
            }
        }

        private async Task ValidateCategoryNameAsync(string categoryName, int id = 0)
        {
            var isNameAlreadyUsed = await _serviceRequestCategoryDbSet.AnyAsync(x => x.Name == categoryName && x.Id != id);

            if (isNameAlreadyUsed)
            {
                throw new ValidationException(ErrorCodes.DuplicatesIntolerable, "category name already exists");
            }
        }
    }
}