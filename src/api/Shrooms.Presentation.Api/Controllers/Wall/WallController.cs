using MapsterMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.ViewModels.Notifications;
using Shrooms.Contracts.ViewModels.User;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Notifications;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Presentation.Api.Filters;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Hubs;
using Shrooms.Presentation.WebViewModels.Models.Wall;
using System.Collections.Generic;
using System.Threading.Tasks;
using X.PagedList;
using X.PagedList.Extensions;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers.Wall
{
    [Authorize]
    [Route("Wall")]
    public class WallController : BaseController
    {
        private readonly IWallService _wallService;
        private readonly IMapper _mapper;
        private readonly INotificationService _notificationService;
        private readonly IPermissionService _permissionService;
        private readonly IHubContext<NotificationHub> _hubContext;

        public WallController(IMapper mapper, IWallService wallService, INotificationService notificationService, IPermissionService permissionService, IHubContext<NotificationHub> hubContext)
        {
            _wallService = wallService;
            _mapper = mapper;
            _notificationService = notificationService;
            _permissionService = permissionService;
            _hubContext = hubContext;
        }

        [HttpGet]
        [Route("List")]
        [PermissionAuthorize(Permission = BasicPermissions.Post)]
        [ProducesResponseType(typeof(IEnumerable<WallListViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetWallList(WallsListFilter filter)
        {
            var wallList = await _wallService.GetWallsListAsync(GetUserAndOrganization(), filter);
            var mappedWallList = _mapper.Map<IEnumerable<WallDto>, IEnumerable<WallListViewModel>>(wallList);
            return Ok(mappedWallList);
        }

        /// <summary>
        ///     Returns wall details
        /// </summary>
        /// <param name="wallId">Wall id</param>
        /// <response code="200">Wall details</response>
        /// <response code="400">Validation response</response>
        /// <returns>Wall details in HTTP response</returns>
        [HttpGet]
        [Route("Details")]
        [PermissionAnyOfAuthorize(BasicPermissions.Post, BasicPermissions.Event)]
        [ProducesResponseType(typeof(WallListViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetWall(int wallId)
        {
            if (wallId <= 0)
            {
                return BadRequest();
            }

            try
            {
                var userAndOrg = GetUserAndOrganization();

                var wall = await _wallService.GetWallDetailsAsync(wallId, userAndOrg);

                if (!await _permissionService.UserHasPermissionAsync(userAndOrg, BasicPermissions.Post) && wall.Type != WallType.Events)
                {
                    return Forbidden();
                }

                var mappedWall = _mapper.Map<WallDto, WallListViewModel>(wall);
                return Ok(mappedWall);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        /// <summary>
        ///     Become wall member
        /// </summary>
        /// <param name="wallId">Wall id</param>
        /// <param name="attendeeId">UserID that should be added to wall</param>
        /// <response code="200">Successfully joined</response>
        /// <response code="400">Validation response</response>
        /// <returns>HTTP Ok</returns>
        [HttpPut]
        [Route("Follow")]
        [PermissionAuthorize(Permission = BasicPermissions.Wall)]
        [ProducesResponseType(typeof(ApplicationUserMinimalViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> JoinWall(int wallId, string attendeeId = null)
        {
            if (wallId <= 0)
            {
                return BadRequest();
            }

            var userAndOrg = GetUserAndOrganization();
            if (string.IsNullOrEmpty(attendeeId))
            {
                attendeeId = userAndOrg.UserId;
            }

            try
            {
                var userDto = await _wallService.JoinOrLeaveWallAsync(wallId, attendeeId, userAndOrg.UserId, userAndOrg.OrganizationId, false);
                var result = _mapper.Map<ApplicationUserMinimalDto, ApplicationUserMinimalViewModel>(userDto);

                return Ok(result);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedException)
            {
                return Forbidden();
            }
        }

        /// <summary>
        ///     Return wall members list
        /// </summary>
        /// <param name="wallId">Wall id</param>
        /// <response code="200">List of wall members</response>
        /// <response code="400">Validation response</response>
        /// <returns>List of wall members wrapped in HTTP response</returns>
        [HttpGet]
        [Route("Members")]
        [PermissionAuthorize(Permission = BasicPermissions.Wall)]
        [ProducesResponseType(typeof(IEnumerable<WallMemberViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetWallMembers(int wallId)
        {
            try
            {
                var userAndOrg = GetUserAndOrganization();
                var wallMembersDto = await _wallService.GetWallMembersAsync(wallId, userAndOrg);
                var result = _mapper.Map<IEnumerable<WallMemberDto>, IEnumerable<WallMemberViewModel>>(wallMembersDto);
                return Ok(result);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("Posts")]
        [PermissionAnyOfAuthorize(BasicPermissions.Post, BasicPermissions.Event)]
        [ProducesResponseType(typeof(PagedWallViewModel<WallPostViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetPagedWall(int wallId, int page = 1, CancellationToken cancellationToken = default)
        {
            if (wallId <= 0)
            {
                return BadRequest();
            }

            try
            {
                var userAndOrg = GetUserAndOrganization();
                var wall = await _wallService.GetWallAsync(wallId, userAndOrg, cancellationToken);

                if (!await _permissionService.UserHasPermissionAsync(userAndOrg, BasicPermissions.Post, cancellationToken) && wall.Type != WallType.Events)
                {
                    return Forbidden();
                }

                var wallPosts = await _wallService.GetWallPostsAsync(page, WebApiConstants.DefaultPageSize, userAndOrg, wallId, cancellationToken);

                var mappedPosts = _mapper.Map<IEnumerable<WallPostViewModel>>(wallPosts);
                var pagedViewModel = new PagedWallViewModel<WallPostViewModel>
                {
                    PagedList = mappedPosts.ToPagedList(1, WebApiConstants.DefaultPageSize),
                    PageSize = WebApiConstants.DefaultPageSize
                };
                return Ok(pagedViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("AllPosts")]
        [PermissionAuthorize(Permission = BasicPermissions.Post)]
        [ProducesResponseType(typeof(PagedWallViewModel<WallPostViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetAllPagedWall(WallsListFilter filter, int page = 1, CancellationToken cancellationToken = default)
        {
            var userAndOrg = GetUserAndOrganization();
            var wallPosts = await _wallService.GetAllPostsAsync(page, WebApiConstants.DefaultPageSize, userAndOrg, filter, cancellationToken);

            var mappedPosts = _mapper.Map<IEnumerable<WallPostViewModel>>(wallPosts);
            var pagedViewModel = new PagedWallViewModel<WallPostViewModel>
            {
                PagedList = mappedPosts.ToPagedList(1, WebApiConstants.DefaultPageSize),
                PageSize = WebApiConstants.DefaultPageSize
            };
            return Ok(pagedViewModel);
        }

        [HttpGet]
        [Route("AllPostsLegacy")]
        [ApiExplorerSettings(IgnoreApi = true)]
        [PermissionAuthorize(Permission = BasicPermissions.Post)]
        public async Task<IActionResult> GetAllPagedWallDeprecated(int page = 1, int wallsType = 1, CancellationToken cancellationToken = default)
        {
            return await GetAllPagedWall((WallsListFilter)wallsType, page, cancellationToken);
        }

        [HttpGet]
        [Route("Search")]
        [PermissionAuthorize(Permission = BasicPermissions.Post)]
        [ProducesResponseType(typeof(PagedWallViewModel<WallPostViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SearchWall(string searchString, int page = 1, CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            var userAndOrg = GetUserAndOrganization();
            var foundWallPosts = await _wallService.SearchWallAsync(searchString, userAndOrg, page, WebApiConstants.DefaultPageSize, cancellationToken);

            var mappedPosts = _mapper.Map<IList<WallPostViewModel>>(foundWallPosts);
            var pagedViewModel = new PagedWallViewModel<WallPostViewModel>
            {
                PagedList = mappedPosts.ToPagedList(1, WebApiConstants.DefaultPageSize),
                PageSize = WebApiConstants.DefaultPageSize
            };
            return Ok(pagedViewModel);
        }

        [HttpPost]
        [Route("Create")]
        [PermissionAuthorize(Permission = BasicPermissions.Wall)]
        public async Task<IActionResult> CreateWall(CreateWallViewModel newWall)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var wallDto = _mapper.Map<CreateWallViewModel, CreateWallDto>(newWall);
            SetOrganizationAndUser(wallDto);

            try
            {
                var wallId = await _wallService.CreateNewWallAsync(wallDto);
                var userAndOrg = GetUserAndOrganization();
                var notificationDto = await _notificationService.CreateForWallAsync(userAndOrg, wallDto, wallId);

                await NotificationHub.SendNotificationToAllUsersAsync(_hubContext, _mapper.Map<NotificationViewModel>(notificationDto), GetUserAndOrganizationHub());

                return Ok(new { Id = wallId });
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [Route("Edit")]
        [PermissionAuthorize(Permission = BasicPermissions.Wall)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> EditWall(UpdateWallViewModel updateWallViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var updateWallDto = _mapper.Map<UpdateWallViewModel, UpdateWallDto>(updateWallViewModel);
            SetOrganizationAndUser(updateWallDto);

            try
            {
                await _wallService.UpdateWallAsync(updateWallDto);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedException)
            {
                return Unauthorized();
            }
        }

        [HttpDelete]
        [Route("Delete")]
        [PermissionAuthorize(Permission = BasicPermissions.Wall)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteWall(int wallId)
        {
            if (wallId <= 0)
            {
                return BadRequest();
            }

            try
            {
                var userAndOrg = GetUserAndOrganization();
                await _wallService.DeleteWallAsync(wallId, userAndOrg, WallType.UserCreated);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
            catch (UnauthorizedException)
            {
                return Unauthorized();
            }
        }
    }
}
