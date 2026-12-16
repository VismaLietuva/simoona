using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MapsterMapper;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects.Models.Permissions;
using Shrooms.Contracts.DataTransferObjects.Models.Roles;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.Roles;
using X.PagedList;
using X.PagedList.Extensions;
using Microsoft.EntityFrameworkCore;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [Route("Role")]
    public class RolesController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IPermissionService _permissionService;
        private readonly IRepository<ApplicationRole> _roleRepository;
        private readonly IRepository<Permission> _permissionRepository;
        private readonly ICustomCache<string, IEnumerable<string>> _permissionsCache;
        private readonly IRepository<ApplicationUser> _applicationUserRepository;

        private readonly IRoleService _roleService;
        private readonly IKudosService _kudosService;

        private readonly ShroomsRoleManager _roleManager;
        private readonly ShroomsUserManager _userManager;

        public RolesController(IMapper mapper,
            IUnitOfWork unitOfWork,
            IPermissionService permissionService,
            ICustomCache<string, IEnumerable<string>> permissionsCache,
            IRoleService roleService,
            IKudosService kudosService,
            ShroomsUserManager userManager = null,
            ShroomsRoleManager roleManager = null)
        {
            _mapper = mapper;
            _unitOfWork = unitOfWork;
            _permissionsCache = permissionsCache;
            _permissionService = permissionService;
            _roleService = roleService;
            _kudosService = kudosService;
            _roleRepository = unitOfWork.GetRepository<ApplicationRole>();
            _permissionRepository = unitOfWork.GetRepository<Permission>();
            _applicationUserRepository = unitOfWork.GetRepository<ApplicationUser>();

            _roleManager = roleManager;
            _userManager = userManager;
        }

        [HttpGet]
        [Route("GetRolesForAutocomplete")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [ProducesResponseType(typeof(IEnumerable<RoleViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetRolesForAutoComplete(string search)
        {
            if (string.IsNullOrEmpty(search))
            {
                return BadRequest("Search string can't be empty");
            }

            var rolesDto = await _roleService.GetRolesForAutocompleteAsync(search, GetUserAndOrganization());
            var rolesViewModel = _mapper.Map<IEnumerable<RoleDto>, IEnumerable<RoleViewModel>>(rolesDto);
            return Ok(rolesViewModel);
        }

        [HttpGet]
        [Route("GetPermissionGroups")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [ProducesResponseType(typeof(IEnumerable<PermissionGroupViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetPermissionGroups()
        {
            var roleGroups = await _permissionService.GetGroupNamesAsync(GetUserAndOrganization().OrganizationId);
            var roleGroupsViewModel = _mapper.Map<IEnumerable<PermissionGroupDto>, IEnumerable<PermissionGroupViewModel>>(roleGroups);
            return Ok(roleGroupsViewModel);
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [Route("Get")]
        [ProducesResponseType(typeof(RoleDetailsViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> Get(string roleId)
        {
            if (string.IsNullOrEmpty(roleId))
            {
                return BadRequest("roleId can't be empty");
            }

            var roleDetailsDto = await _roleService.GetRoleByIdAsync(GetUserAndOrganization(), roleId);
            var roleDetailsViewModel = _mapper.Map<RoleDetailsDto, RoleDetailsViewModel>(roleDetailsDto);
            return Ok(roleDetailsViewModel);
        }

        [HttpGet]
        [Route("GetUsersForAutoComplete")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        public async Task<IEnumerable<ApplicationUserViewModel>> GetUsersForAutoComplete(string s)
        {
            IEnumerable<ApplicationUserViewModel> applicationUserViewModels;

            if (!string.IsNullOrEmpty(s))
            {
                var applicationUsers = await _applicationUserRepository.Get(e => (e.FirstName + " " + e.LastName).Contains(s)).ToListAsync();

                applicationUserViewModels = _mapper.Map<IEnumerable<ApplicationUser>, IEnumerable<ApplicationUserViewModel>>(applicationUsers);
            }
            else
            {
                return null;
            }

            return applicationUserViewModels;
        }

        [HttpPost]
        [ValidationFilter]
        [Route("Post")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
        public async Task<IActionResult> Post([FromBody] RoleMiniViewModel roleViewModel)
        {
            if (await _roleRepository.Get(r => r.Name == roleViewModel.Name).AnyAsync())
            {
                return BadRequest(Resources.Models.Role.Role.RoleNameExistsError);
            }

            roleViewModel.Id = Guid.NewGuid().ToString();

            var role = _mapper.Map<RoleMiniViewModel, ApplicationRole>(roleViewModel);
            role.CreatedTime = DateTime.UtcNow;
            role.OrganizationId = GetUserAndOrganization().OrganizationId;

            await _roleManager.CreateAsync(role);
            await AssignPermissionsToRoleAsync(roleViewModel, role);
            await AssignUsersToRole(roleViewModel);
            _permissionsCache.Clear();

            return Ok(role.Id);
        }

        [HttpPut]
        [ValidationFilter]
        [Route("Put")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
        public async Task<IActionResult> Put([FromBody] RoleMiniViewModel roleViewModel)
        {
            if (_roleRepository.Get(r => r.Name == roleViewModel.Name && r.Id != roleViewModel.Id).Any())
            {
                return BadRequest(Resources.Models.Role.Role.RoleNameExistsError);
            }

            var role = await _roleRepository.Get(r => r.Id == roleViewModel.Id, includeProperties: "Permissions").FirstAsync();
            _mapper.Map(roleViewModel, role);
            role.OrganizationId = GetUserAndOrganization().OrganizationId;

            await AssignPermissionsToRoleAsync(roleViewModel, role);
            var removedUserIds = await AssignUsersToRole(roleViewModel);
            _permissionsCache.Clear();
            await _kudosService.RemoveWelcomeKudosWithoutPermissionAsync(removedUserIds, role.OrganizationId);

            return Ok(role.Id);
        }

        [HttpDelete]
        [Route("Delete")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Delete(string roleId)
        {
            var role = await _roleManager.FindByIdAsync(roleId);

            if (role == null)
            {
                return NotFound();
            }

            var memberIds = (await _userManager.GetUsersInRoleAsync(role.Name)).Select(user => user.Id).ToList();
            await _roleManager.DeleteAsync(role);
            _permissionsCache.Clear();
            await _kudosService.RemoveWelcomeKudosWithoutPermissionAsync(memberIds, GetUserAndOrganization().OrganizationId);

            return Ok();
        }

        [HttpGet]
        [Route("GetPaged")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Role)]
        public async Task<PagedViewModel<RoleViewModel>> GetPaged(int page = 1,
            int pageSize = WebApiConstants.DefaultPageSize,
            string s = "",
            string sort = "Name",
            string dir = "",
            string includeProperties = "")
        {
            var sortString = string.IsNullOrEmpty(sort) ? null : $"{sort} {dir}";

            var roles = await GetRolesAsync(sortString, includeProperties, s);

            var rolesViewModel = _mapper.Map<IEnumerable<ApplicationRole>, IEnumerable<RoleViewModel>>(roles);

            var pagedList = rolesViewModel.ToPagedList(page, pageSize);

            var pagedModel = new PagedViewModel<RoleViewModel>
            {
                PagedList = pagedList,
                PageCount = pagedList.PageCount,
                ItemCount = pagedList.TotalItemCount,
                PageSize = pageSize
            };

            return pagedModel;
        }

        private async Task<IEnumerable<ApplicationRole>> GetRolesAsync(string sortString, string includeProperties, string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return await _roleRepository.Get(orderBy: sortString, includeProperties: includeProperties).ToListAsync();
            }

            return await _roleRepository.Get(r => r.Name.Contains(s) || r.Organization.ShortName.Contains(s), orderBy: sortString, includeProperties: includeProperties).ToListAsync();
        }

        private async Task AssignPermissionsToRoleAsync(RoleMiniViewModel roleViewModel, ApplicationRole role)
        {
            // A request without permissions leaves them as they are, so a client that only renames a role
            // or changes its members cannot take every permission off it by leaving the field out.
            // AssignUsersToRole treats a missing users list the same way.
            if (roleViewModel.Permissions != null)
            {
                var currentPermissionIds = role.Permissions?.Select(p => p.Id).ToList() ?? new List<int>();
                var requestedGroups = roleViewModel.Permissions
                    .Select(p => new PermissionGroupDto { Name = p.Name, ActiveScope = p.ActiveScope })
                    .ToList();

                var permissionIds = (await _roleService.GetPermissionIdsToAssignAsync(GetUserAndOrganization().OrganizationId, currentPermissionIds, requestedGroups)).ToList();
                role.Permissions = await _permissionRepository.Get(p => permissionIds.Contains(p.Id)).ToListAsync();
            }

            _roleRepository.Update(role);
            await _unitOfWork.SaveAsync();
        }

        private async Task<IReadOnlyCollection<string>> AssignUsersToRole(RoleMiniViewModel roleViewModel)
        {
            // Like permissions: a request without users leaves the members as they are. Mapping a missing list
            // gives an empty one, which would take every member off the role.
            if (roleViewModel.Users == null)
            {
                return Array.Empty<string>();
            }

            var usersInModelIds = _mapper.Map<IEnumerable<ApplicationUserViewModel>, string[]>(roleViewModel.Users);
            var existingUsersInRole = await _userManager.GetUsersInRoleAsync(roleViewModel.Name);
            var existingUserIds = existingUsersInRole.Select(u => u.Id).ToHashSet();

            var usersToAdd = await _applicationUserRepository.Get(u => !existingUserIds.Contains(u.Id) && usersInModelIds.Contains(u.Id)).ToListAsync();

            foreach (var user in usersToAdd)
            {
                var state = await _userManager.AddToRoleAsync(user, roleViewModel.Name);
                if (!state.Succeeded)
                {
                    throw new SystemException(state.Errors.Aggregate(new StringBuilder(), (sb, a) => sb.AppendLine(string.Join(", ", a.Description)), sb => sb.ToString()));
                }
            }

            var usersToRemove = await _applicationUserRepository.Get(u => existingUserIds.Contains(u.Id) && !usersInModelIds.Contains(u.Id)).ToListAsync();

            foreach (var user in usersToRemove)
            {
                var state = await _userManager.RemoveFromRoleAsync(user, roleViewModel.Name);
                if (!state.Succeeded)
                {
                    throw new SystemException(state.Errors.Aggregate(new StringBuilder(), (sb, a) => sb.AppendLine(string.Join(", ", a.Description)), sb => sb.ToString()));
                }
            }

            return usersToRemove.Select(user => user.Id).ToList();
        }
    }
}
