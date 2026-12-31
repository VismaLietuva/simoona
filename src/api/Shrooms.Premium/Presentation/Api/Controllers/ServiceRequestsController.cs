using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.DataTransferObjects.Models.Kudos;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Domain.Services.KudosShop;
using Shrooms.Premium.Domain.Services.ServiceRequests;
using Shrooms.Premium.Presentation.WebViewModels.KudosShop;
using Shrooms.Premium.Presentation.WebViewModels.ServiceRequests;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Shrooms.Presentation.Common.Helpers;
using X.PagedList.EF;
using X.PagedList;

namespace Shrooms.Premium.Presentation.Api.Controllers
{
    [Authorize]
    public class ServiceRequestsController : BaseController
    {
        private static readonly string[] IncludableNavigations =
        {
            nameof(ServiceRequest.Priority),
            nameof(ServiceRequest.Status),
            nameof(ServiceRequest.Employee),
            nameof(ServiceRequest.KudosShopItem)
        };

        private readonly IUnitOfWork _uow;
        private readonly IRepository<ServiceRequest> _serviceRequestRepository;
        private readonly IRepository<ServiceRequestCategory> _categoryRepository;
        private readonly IRepository<ServiceRequestPriority> _priorityRepository;
        private readonly IRepository<ServiceRequestStatus> _statusRepository;
        private readonly IRepository<ServiceRequestComment> _commentRepository;
        private readonly IKudosShopService _kudosShopService;
        private readonly IServiceRequestService _serviceRequestService;
        private readonly IServiceRequestExportService _serviceRequestExportService;
        private readonly IPermissionService _permissionService;
        private readonly IMapper _mapper;

        public ServiceRequestsController(IMapper mapper,
            IUnitOfWork unitOfWork,
            IKudosShopService kudosShopService,
            IPermissionService permissionService,
            IServiceRequestService serviceRequestService,
            IServiceRequestExportService serviceRequestExportService)
        {
            _categoryRepository = unitOfWork.GetRepository<ServiceRequestCategory>();
            _priorityRepository = unitOfWork.GetRepository<ServiceRequestPriority>();
            _statusRepository = unitOfWork.GetRepository<ServiceRequestStatus>();
            _commentRepository = unitOfWork.GetRepository<ServiceRequestComment>();
            _serviceRequestRepository = unitOfWork.GetRepository<ServiceRequest>();
            _kudosShopService = kudosShopService;
            _permissionService = permissionService;
            _serviceRequestService = serviceRequestService;
            _serviceRequestExportService = serviceRequestExportService;
            _uow = unitOfWork;
            _mapper = mapper;
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(typeof(ServiceRequestViewModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Get(int id, string includeProperties = "", CancellationToken cancellationToken = default)
        {
            var model = await _serviceRequestRepository
                .Get(f => f.Id == id, includeProperties: IncludableOnly(includeProperties))
                .FirstOrDefaultAsync(cancellationToken);

            var access = model == null
                ? RequestAccess.None
                : await GetAccessAsync(model.Id, model.EmployeeId, model.CategoryName, cancellationToken);

            // A request the caller may not see answers the same as one that does not exist.
            if (access == RequestAccess.None)
            {
                return NotFound();
            }

            var viewModel = _mapper.Map<ServiceRequest, ServiceRequestViewModel>(model);
            viewModel.IsCloseable = access == RequestAccess.Assignee;
            viewModel.NeedsMyApproval = (await _serviceRequestService.GetIdsNeedingMyApprovalAsync(new[] { id }, GetUserAndOrganization(), cancellationToken)).Contains(id);
            viewModel.CanDecideAsCoach = await _serviceRequestService.CanDecideAsCoachAsync(id, GetUserAndOrganization(), cancellationToken);

            return Ok(viewModel);
        }

        [HttpPut]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> CoachDecision([FromBody] ServiceRequestCoachDecisionViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var request = await _serviceRequestRepository
                .Get(r => r.Id == model.ServiceRequestId)
                .Select(r => new { r.EmployeeId, r.CategoryName })
                .FirstOrDefaultAsync();

            if (request == null || await GetAccessAsync(model.ServiceRequestId, request.EmployeeId, request.CategoryName, CancellationToken.None) == RequestAccess.None)
            {
                return NotFound();
            }

            try
            {
                await _serviceRequestService.SetCoachDecisionAsync(model.ServiceRequestId, model.Decision.Value, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbidden();
            }

            return Ok();
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<PagedViewModel<ServiceRequestViewModel>> GetPagedFiltered(string includeProperties = null, int page = 1, int pageSize = WebApiConstants.DefaultPageSize, string sortBy = null, string sortOrder = "", string search = "", string priority = "", string status = "", string serviceRequestCategory = "", CancellationToken cancellationToken = default)
        {
            search ??= string.Empty;
            priority ??= string.Empty;
            status ??= string.Empty;
            serviceRequestCategory ??= string.Empty;

            // Every word has to match something, but each may match a different
            // field, so "ann smith" spans FirstName and LastName instead of
            // being looked for verbatim in either one.
            // Capped because each word becomes its own SQL parameter and CHARINDEX call.
            var searchWords = search
                .Split(WebApiConstants.SearchSplitter, StringSplitOptions.RemoveEmptyEntries)
                .Take(WebApiConstants.MaxSearchWords)
                .ToArray();
            var hasSearch = searchWords.Length > 0;

            if (await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ServiceRequest, cancellationToken))
            {
                Expression<Func<ServiceRequest, bool>> filter = u =>
                    (!hasSearch || searchWords.Count(word =>
                        u.Title.Contains(word) ||
                        u.Employee.FirstName.Contains(word) ||
                        u.Employee.LastName.Contains(word)) == searchWords.Length) &&
                    u.Priority.Title.Contains(priority) &&
                    u.Status.Title.Contains(status) &&
                    (string.IsNullOrEmpty(serviceRequestCategory) || u.CategoryName == serviceRequestCategory);

                return await GetFilteredPagedAsync(includeProperties, page, pageSize, sortBy, sortOrder, filter, cancellationToken);
            }

            var id = User.Identity.GetUserId();
            var assigneeCategoriesNames = await GetAssignedCategoryNamesAsync(id, cancellationToken);

            Expression<Func<ServiceRequest, bool>> filterForCurrentUser = u =>
                (u.EmployeeId == id &&
                // Title only: this clause is already the viewer's own requests, so
                // matching their own name would match every one of them.
                (!hasSearch || searchWords.Count(word => u.Title.Contains(word)) == searchWords.Length) &&
                u.Priority.Title.Contains(priority) &&
                u.Status.Title.Contains(status) &&
                (string.IsNullOrEmpty(serviceRequestCategory) || u.CategoryName == serviceRequestCategory))
                ||
                    ((!hasSearch || searchWords.Count(word =>
                        u.Title.Contains(word) ||
                        u.Employee.FirstName.Contains(word) ||
                        u.Employee.LastName.Contains(word)) == searchWords.Length) &&
                    u.Priority.Title.Contains(priority) &&
                    u.Status.Title.Contains(status) &&
                    (string.IsNullOrEmpty(serviceRequestCategory) || u.CategoryName == serviceRequestCategory) &&
                    (assigneeCategoriesNames.Contains(u.CategoryName) ||
                     (u.CategoryName == BusinessLayerConstants.AdditionalHardwareServiceCategory && u.Employee.ManagerId == id)));

            var serviceRequestPage = await GetFilteredPagedAsync(includeProperties, page, pageSize, sortBy, sortOrder, filterForCurrentUser, cancellationToken);

            foreach (var serviceRequest in serviceRequestPage.PagedList)
            {
                if (assigneeCategoriesNames.Contains(serviceRequest.CategoryName))
                {
                    serviceRequest.IsCloseable = true;
                }
            }

            return serviceRequestPage;
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<IActionResult> TeamPendingCount(CancellationToken cancellationToken = default)
        {
            var count = await _serviceRequestService.GetTeamPendingCountAsync(GetUserAndOrganization(), cancellationToken);

            return Ok(new { count });
        }

        private async Task<PagedViewModel<ServiceRequestViewModel>> GetFilteredPagedAsync(string includeProperties = null, int page = 1, int pageSize = WebApiConstants.DefaultPageSize, string sort = null, string dir = "", Expression<Func<ServiceRequest, bool>> filter = null, CancellationToken cancellationToken = default)
        {
            var sortQuery = string.IsNullOrEmpty(sort) ? null : $"{sort} {dir}";

            var models = await _serviceRequestRepository
                .Get(includeProperties: IncludableOnly(includeProperties), filter: filter, orderBy: sortQuery ?? "Created")
                .ToPagedListAsync(page, pageSize, null, cancellationToken);

            var rows = _mapper.Map<IEnumerable<ServiceRequest>, IEnumerable<ServiceRequestViewModel>>(models).ToList();
            var needingMyApproval = await _serviceRequestService.GetIdsNeedingMyApprovalAsync(rows.Select(row => row.Id), GetUserAndOrganization(), cancellationToken);

            foreach (var row in rows)
            {
                row.NeedsMyApproval = needingMyApproval.Contains(row.Id);
            }

            var pagedModel = new StaticPagedList<ServiceRequestViewModel>(rows, models.PageNumber, models.PageSize, models.TotalItemCount);

            var result = new PagedViewModel<ServiceRequestViewModel>
            {
                PagedList = pagedModel,
                PageCount = pagedModel.PageCount,
                ItemCount = pagedModel.TotalItemCount,
                PageSize = pageSize
            };

            return result;
        }

        /// <summary>
        /// The number behind the sidebar badge and the list heading, so they do not have to
        /// ask GetPagedFiltered for a page of each pending status to read its item count.
        /// Counts the requests GetPagedFiltered would show the caller.
        /// </summary>
        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
        public async Task<IActionResult> PendingCount(CancellationToken cancellationToken = default)
        {
            return Ok(await _serviceRequestService.GetPendingCountAsync(GetUserAndOrganization(), cancellationToken));
        }

        // The include list comes from the client, and the repository loads any
        // navigation path on the entity, so Employee.Manager.ManagedUsers or
        // Employee.Room.ApplicationUsers would pull whole teams of users into
        // memory. Only what ServiceRequestViewModel shows is loaded; anything
        // else is dropped, the way the repository already drops paths that do
        // not exist.
        private static string IncludableOnly(string includeProperties)
        {
            var includable = (includeProperties ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(path => IncludableNavigations.Contains(path, StringComparer.OrdinalIgnoreCase))
                .Concat(new[] { nameof(ServiceRequest.Status), nameof(ServiceRequest.Employee), $"{nameof(ServiceRequest.Employee)}.{nameof(ApplicationUser.Manager)}", nameof(ServiceRequest.CoachDecisionBy) })
                .Distinct(StringComparer.OrdinalIgnoreCase);

            return string.Join(", ", includable);
        }

        private enum RequestAccess
        {
            None,
            Owner,
            Assignee,
            Admin,
            Coach
        }

        // The rule GetPagedFiltered applies to the list: admins see every request, anyone else
        // the ones they created, the ones in categories they are assigned to, and their reports'
        // Additional Hardware requests. Assignees are also the ones who may close a request.
        private async Task<RequestAccess> GetAccessAsync(int requestId, string ownerId, string categoryName, CancellationToken cancellationToken)
        {
            var userAndOrganization = GetUserAndOrganization();

            if (await _permissionService.UserHasPermissionAsync(userAndOrganization, AdministrationPermissions.ServiceRequest, cancellationToken))
            {
                return RequestAccess.Admin;
            }

            var assignedCategoryNames = await GetAssignedCategoryNamesAsync(userAndOrganization.UserId, cancellationToken);

            if (assignedCategoryNames.Contains(categoryName))
            {
                return RequestAccess.Assignee;
            }

            if (ownerId == userAndOrganization.UserId)
            {
                return RequestAccess.Owner;
            }

            var isCoach = await _serviceRequestRepository
                .Get(r => r.Id == requestId &&
                          r.CategoryName == BusinessLayerConstants.AdditionalHardwareServiceCategory &&
                          r.Employee.ManagerId == userAndOrganization.UserId)
                .AnyAsync(cancellationToken);

            return isCoach ? RequestAccess.Coach : RequestAccess.None;
        }

        private async Task<List<string>> GetAssignedCategoryNamesAsync(string userId, CancellationToken cancellationToken)
        {
            return (await _serviceRequestService.GetCategoriesAsync(cancellationToken))
                .Where(category => category.Assignees.Any(assignee => assignee.Id == userId))
                .Select(category => category.Name)
                .ToList();
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<List<ServiceRequestCategory>> GetCategories()
        {
            return await _categoryRepository.Get().OrderBy(cat => cat.Name).ToListAsync();
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<List<ServiceRequestPriority>> GetPriorities()
        {
            return await _priorityRepository.Get().ToListAsync();
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        public async Task<IActionResult> KudosShopItemsExist()
        {
            return Ok(await _kudosShopService.ItemsExistAsync(GetUserAndOrganization()));
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<IEnumerable<KudosShopItemViewModel>> GetKudosShopItems()
        {
            var userOrganization = GetUserAndOrganization();
            var kudosShopItemsTask = await _kudosShopService.GetAllItemsAsync(userOrganization);
            var kudosShopItems = _mapper.Map<IEnumerable<KudosShopItemDto>, IEnumerable<KudosShopItemViewModel>>(kudosShopItemsTask);
            return kudosShopItems;
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<List<ServiceRequestStatus>> GetStatuses()
        {
            return await _statusRepository.Get().ToListAsync();
        }

        [HttpGet]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        public async Task<IEnumerable<ServiceRequestCommentViewModel>> GetComments(int requestId, CancellationToken cancellationToken = default)
        {
            var request = await _serviceRequestRepository
                .Get(r => r.Id == requestId)
                .Select(r => new { r.EmployeeId, r.CategoryName })
                .FirstOrDefaultAsync(cancellationToken);

            // Same answer as for a request that does not exist.
            if (request == null || await GetAccessAsync(requestId, request.EmployeeId, request.CategoryName, cancellationToken) == RequestAccess.None)
            {
                return Enumerable.Empty<ServiceRequestCommentViewModel>();
            }

            var model = await _commentRepository.Get(includeProperties: "Employee", filter: c => c.ServiceRequestId == requestId).ToListAsync(cancellationToken);
            return _mapper.Map<IEnumerable<ServiceRequestComment>, IEnumerable<ServiceRequestCommentViewModel>>(model);
        }

        [HttpPost]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PostComment([FromBody] ServiceRequestCommentPostViewModel postModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var comment = _mapper.Map<ServiceRequestCommentPostViewModel, ServiceRequestCommentDto>(postModel);

            try
            {
                await _serviceRequestService.CreateCommentAsync(comment, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbidden();
            }

            return Ok();
        }

        [HttpPost]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Create(ServiceRequestCreateViewModel newServiceRequest)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var newServiceRequestDto = _mapper.Map<ServiceRequestCreateViewModel, ServiceRequestDto>(newServiceRequest);

            try
            {
                await _serviceRequestService.CreateNewServiceRequestAsync(newServiceRequestDto, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }

            return Ok();
        }

        [HttpPut]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Update(ServiceRequestUpdateViewModel serviceRequest)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var serviceRequestDto = _mapper.Map<ServiceRequestUpdateViewModel, ServiceRequestDto>(serviceRequest);

            try
            {
                await _serviceRequestService.UpdateServiceRequestAsync(serviceRequestDto, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbidden();
            }

            return Ok();
        }

        [HttpPut]
        [PermissionAuthorize(BasicPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> MarkAsDone(int id)
        {
            try
            {
                await _serviceRequestService.MoveRequestToDoneAsync(id, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbidden();
            }

            return Ok();
        }

        [HttpDelete]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Delete(int id)
        {
            var model = await _serviceRequestRepository.GetByIdAsync(id);

            if (model == null)
            {
                return NotFound();
            }

            _serviceRequestRepository.Delete(model);
            await _uow.SaveAsync();
            return Ok();
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(typeof(IEnumerable<ServiceRequestCategoryDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetServiceRequestCategories()
        {
            var serviceRequestCategoriesDto = await _serviceRequestService.GetCategoriesAsync();

            return Ok(serviceRequestCategoriesDto);
        }

        [HttpPost]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [AllowPersonalAccessToken]
        public async Task<IActionResult> CreateCategory(ServiceRequestCategoryCreateViewModel category)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                var newCategory = _mapper.Map<ServiceRequestCategoryCreateViewModel, ServiceRequestCategoryDto>(category);
                await _serviceRequestService.CreateCategoryAsync(newCategory, GetUserAndOrganization().UserId);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(typeof(ServiceRequestCategoryDto), StatusCodes.Status200OK)]
        public async Task<IActionResult> EditCategory(int categoryId)
        {
            try
            {
                var categoryDto = await _serviceRequestService.GetCategoryAsync(categoryId);

                return Ok(categoryDto);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> EditCategory(ServiceRequestCategoryViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                var modelDto = _mapper.Map<ServiceRequestCategoryViewModel, ServiceRequestCategoryDto>(model);
                await _serviceRequestService.EditCategoryAsync(modelDto, GetUserAndOrganization().UserId);

                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpDelete]
        [PermissionAuthorize(Permission = AdministrationPermissions.ServiceRequest)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveCategory(int categoryId)
        {
            try
            {
                await _serviceRequestService.DeleteCategoryAsync(categoryId, GetUserAndOrganization().UserId);

                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.ServiceRequest)]
        public async Task<IActionResult> GetServiceRequestsAsExcel()
        {
            var userId = GetUserAndOrganization().UserId;
            Expression<Func<ServiceRequest, bool>> filter = null;
            var isAdmin = await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ServiceRequest);

            if (!isAdmin)
            {
                var assigneeCategoriesNames = (await _serviceRequestService.GetCategoriesAsync())
                        .Where(x => x.Assignees.Select(y => y.Id).Contains(userId))
                        .Select(x => x.Name);

                filter = u =>
                    u.EmployeeId == userId || assigneeCategoriesNames.Contains(u.CategoryName);
            }

            try
            {
                var export = await _serviceRequestExportService.ExportToExcelAsync(GetUserAndOrganization(), filter);
                return File(export.Content, "application/vnd.ms-excel", export.FileName);
            }
            catch (ValidationException e)
            {
                return BadRequest(e.Message);
            }
        }
    }
}
