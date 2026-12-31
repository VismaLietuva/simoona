using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MapsterMapper;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.BlacklistUsers;
using Shrooms.Contracts.DataTransferObjects.Models.Administration;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Seats;
using Shrooms.Domain.Exceptions.Exceptions.UserAdministration;
using Shrooms.Domain.Extensions;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Administration;
using Shrooms.Domain.Services.BlacklistUsers;
using Shrooms.Domain.Services.Impersonate;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Picture;
using Shrooms.Domain.Services.Projects;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.UserService;
using Shrooms.Presentation.Common.Controllers.Kudos;
using Shrooms.Presentation.Common.Controllers.Wall;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Helpers;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.BlacklistUsers;
using Shrooms.Presentation.WebViewModels.Models.Profile.JobPosition;
using Shrooms.Presentation.WebViewModels.Models.User;
using X.PagedList;
using X.PagedList.Extensions;
using Microsoft.EntityFrameworkCore;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [Route("ApplicationUser")]
    public partial class UserDeprecatedController
    {
        private readonly IMapper _mapper;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IRepository<Room> _roomRepository;
        private readonly IRepository<ApplicationUser> _applicationUserRepository;
        private readonly IRepository<Seat> _seatRepository;

        private readonly IRepository<QualificationLevel> _qualificationLevelRepository;
        private readonly IRepository<ApplicationRole> _rolesRepository;
        private readonly IRepository<Exam> _examsRepository;
        private readonly IRepository<Skill> _skillsRepository;
        private readonly IRepository<JobPosition> _jobPositionsRepository;
        private readonly IImpersonateService _impersonateService;
        private readonly IAdministrationUsersService _administrationUsersService;
        private readonly IPermissionService _permissionService;
        private readonly IUserService _userService;
        private readonly IOrganizationService _organizationService;
        private readonly IRoleService _roleService;
        private readonly ShroomsUserManager _userManager;
        private readonly ICustomCache<string, IEnumerable<string>> _permissionsCache;
        private readonly IProjectsService _projectService;
        private readonly IKudosService _kudosService;
        private readonly IPictureService _pictureService;
        private readonly IBlacklistService _blacklistService;

        public UserDeprecatedController(IMapper mapper,
            IUnitOfWork unitOfWork,
            ShroomsUserManager userManager,
            IImpersonateService impersonateService,
            IAdministrationUsersService administrationUsersService,
            IPermissionService permissionService,
            IOrganizationService organizationService,
            IUserService userService,
            ICustomCache<string, IEnumerable<string>> permissionsCache,
            IRoleService roleService,
            IProjectsService projectService,
            IKudosService kudosService,
            IPictureService pictureService,
            IBlacklistService blacklistService)
        {
            _mapper = mapper;
            _unitOfWork = unitOfWork;
            _roomRepository = _unitOfWork.GetRepository<Room>();
            _applicationUserRepository = _unitOfWork.GetRepository<ApplicationUser>();
            _seatRepository = _unitOfWork.GetRepository<Seat>();
            _rolesRepository = unitOfWork.GetRepository<ApplicationRole>();
            _examsRepository = _unitOfWork.GetRepository<Exam>();
            _skillsRepository = _unitOfWork.GetRepository<Skill>();
            _jobPositionsRepository = _unitOfWork.GetRepository<JobPosition>();
            _qualificationLevelRepository = _unitOfWork.GetRepository<QualificationLevel>();
            _impersonateService = impersonateService;
            _administrationUsersService = administrationUsersService;
            _permissionService = permissionService;
            _organizationService = organizationService;
            _permissionsCache = permissionsCache;
            _userService = userService;
            _userManager = userManager;
            _roleService = roleService;
            _projectService = projectService;
            _kudosService = kudosService;
            _pictureService = pictureService;
            _blacklistService = blacklistService;
        }

        private async Task<bool> HasPermissionAsync(UserAndOrganizationDto userOrg, string permission)
        {
            return await _permissionService.UserHasPermissionAsync(userOrg, permission);
        }

        [HttpDelete]
        [Route("Delete")]
        [PermissionAuthorize(Permission = AdministrationPermissions.ApplicationUser)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteUser(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return BadRequest();
            }

            var canNotBeDeleted = await _kudosService.HasPendingKudosAsync(id);

            if (canNotBeDeleted)
            {
                return StatusCode(405, "Employee has pending kudos");
            }

            await _userService.DeleteAsync(id, GetUserAndOrganization());
            return Ok();
        }

        [Route("GetUsersAsExcel")]
        [PermissionAuthorize(Permission = AdministrationPermissions.ApplicationUser)]
        public async Task<IActionResult> GetUsersAsExcel()
        {
            var content = await _administrationUsersService.GetAllUsersExcelAsync("Users", GetOrganizationId());

            // TODO: Return file content as download
            return Ok(content);
        }

        #region private methods

        private async Task<bool> RolesDifferAsync(ApplicationUser user, IEnumerable<string> roleIds)
        {
            // The same lookup as MapJobInfoAsync, which gives the form the ids it sends back.
            var currentNames = await _userManager.GetRolesAsync(user);
            var currentIds = await _rolesRepository.Get(role => currentNames.Contains(role.Name)).Select(role => role.Id).ToListAsync();

            return !currentIds.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(roleIds);
        }

        private async Task UpdateRolesAsync(ApplicationUser user, IEnumerable<string> roleIds)
        {
            var currentRoles = await _userManager.GetRolesAsync(user);
            if (currentRoles.Any())
            {
                await _userManager.RemoveFromRolesAsync(user, currentRoles);
            }

            if (roleIds == null)
            {
                return;
            }

            foreach (var id in roleIds)
            {
                var role = await _rolesRepository.GetByIdAsync(id);
                if (role == null)
                {
                    throw new Exception(string.Format(Resources.Common.DoesNotExist + " Id: {1}", "Role", id));
                }

                await _userManager.AddToRoleAsync(user, role.Name);
            }
        }

        #endregion

        [Route("GetAll")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<IEnumerable<ApplicationUserViewModel>> GetAll()
        {
            var applicationUsers = await _applicationUserRepository.Get().ToListAsync();
            return _mapper.Map<IEnumerable<ApplicationUser>, List<ApplicationUserViewModel>>(applicationUsers);
        }

        [Route("Get")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(typeof(ApplicationUserViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> Get(string id, string includeProperties = "")
        {
            var user = await _applicationUserRepository.Get(e => e.Id == id, includeProperties: includeProperties).FirstOrDefaultAsync();
            if (user == null)
            {
                return StatusCode(404, string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName));
            }

            var model = _mapper.Map<ApplicationUser, ApplicationUserViewModel>(user);
            model.IsAdmin = await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), "APPLICATIONUSER_ADMINISTRATION");

            return Ok(model);
        }

        [Route("GetByRoom")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<IEnumerable<ApplicationUserViewModel>> GetByRoomAsync(int roomId, string includeProperties = "")
        {
            var newUserRoleId = await _roleService.GetRoleIdByNameAsync(Roles.NewUser);

            var applicationUsers = _applicationUserRepository
                .Get(e => e.Room.Id == roomId, includeProperties: includeProperties)
                .Where(_roleService.ExcludeUsersWithRole(newUserRoleId));

            var applicationUsersViewModel = _mapper.Map<IEnumerable<ApplicationUser>, IEnumerable<ApplicationUserViewModel>>(applicationUsers);
            return applicationUsersViewModel;
        }

        [Route("GetByFloor")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<IEnumerable<ApplicationUserViewModel>> GetByFloorAsync(int floorId, string includeProperties = "")
        {
            var newUserRoleId = await _roleService.GetRoleIdByNameAsync(Roles.NewUser);

            var applicationUsers = _applicationUserRepository
                .Get(e => e.Room.FloorId == floorId, includeProperties: includeProperties)
                .Where(_roleService.ExcludeUsersWithRole(newUserRoleId));

            return _mapper.Map<IEnumerable<ApplicationUser>, IEnumerable<ApplicationUserViewModel>>(applicationUsers);
        }

        [Route("GetByUserName")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<ApplicationUserViewModel> GetByUserName(string userName, string includeProperties = "")
        {
            var applicationUser = await _applicationUserRepository.Get(e => e.UserName == userName, includeProperties: includeProperties).FirstOrDefaultAsync();
            return _mapper.Map<ApplicationUser, ApplicationUserViewModel>(applicationUser);
        }

        [Route("GetPaged")]
        [HttpGet, HttpPost]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<PagedViewModel<AdministrationUserDto>> GetPaged(int page = 1,
            int pageSize = WebApiConstants.DefaultPageSize,
            string s = "",
            string sort = "LastName",
            string dir = "",
            string filter = null,
            string includeProperties = "")
        {
            var sortQuery = string.IsNullOrEmpty(sort) ? null : $"{sort} {dir}";
            FilterDto[] filterModel = null;

            if (!string.IsNullOrWhiteSpace(filter))
            {
                filterModel = System.Text.Json.JsonSerializer.Deserialize<FilterDto[]>(filter);
                includeProperties += (includeProperties != string.Empty ? "," : string.Empty) + "Projects";

                filterModel ??= new[] { System.Text.Json.JsonSerializer.Deserialize<FilterDto>(filter) };
            }

            var administrationUsersDto = await _administrationUsersService.GetAllUsersAsync(sortQuery, s, filterModel, includeProperties);

            return await PagedViewModel(page, pageSize, administrationUsersDto);
        }

        private static async Task<PagedViewModel<T>> PagedViewModel<T>(int page, int pageSize, IEnumerable<T> officeUsers)
            where T : class
        {
            var officeUserPagedViewModel = officeUsers.ToPagedList(page, pageSize);

            var pagedModel = new PagedViewModel<T>
            {
                PagedList = officeUserPagedViewModel,
                PageCount = officeUserPagedViewModel.PageCount,
                ItemCount = officeUserPagedViewModel.TotalItemCount,
                PageSize = pageSize
            };

            return pagedModel;
        }

        [Route("GetJobTitleForAutoComplete")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<List<string>> GetJobTitleForAutoComplete(string query)
        {
            var userOrg = GetUserAndOrganization();
            var q = query.ToLowerInvariant();

            var jobPositions = await _jobPositionsRepository
                .Get(p => p.OrganizationId == userOrg.OrganizationId && p.Title.ToLower().Contains(q))
                .Select(p => p.Title)
                .OrderBy(p => p)
                .ToListAsync();

            return jobPositions;
        }

        [Route("GetDetails/{id}")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserDetailsViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetDetails(string id, CancellationToken cancellationToken = default)
        {
            var user = await _applicationUserRepository
                .Get(u => u.Id == id, includeProperties: WebApiConstants.PropertiesForUserDetails)
                .FirstOrDefaultAsync(cancellationToken);

            if (user == null)
            {
                return StatusCode(404, new[]
                {
                    string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName)
                });
            }

            var model = _mapper.Map<ApplicationUserDetailsViewModel>(user);

            // Working hours belong to job info, which only applies to people on the employee list
            // and to new users who are not confirmed yet.
            if (!(await _permissionService.GetUserPermissionsAsync(user.Id, user.OrganizationId, cancellationToken)).Contains(BasicPermissions.EmployeeList)
                && !await _applicationUserRepository
                    .Get(u => u.Id == user.Id)
                    .Where(_roleService.OnlyUsersWithRoleName(Roles.NewUser))
                    .AnyAsync(cancellationToken))
            {
                model.WorkingHours = null;
            }

            // One permanent desk per person, enforced by SeatService.
            var permanentSeat = await _seatRepository
                .Get(s => s.OwnerId == user.Id && s.Type == SeatType.Permanent, includeProperties: "Room,Room.Floor,Room.Floor.Office")
                .FirstOrDefaultAsync(cancellationToken);
            model.PermanentSeat = _mapper.Map<PermanentSeatViewModel>(permanentSeat);

            await InfoWithAdditionalPermissionsAsync(user, model);

            return Ok(model);
        }

        private async Task InfoWithAdditionalPermissionsAsync(ApplicationUser user, ApplicationUserDetailsViewModel model)
        {
            var userOrg = GetUserAndOrganization();
            var permissions = (await _permissionService.GetUserPermissionsAsync(userOrg.UserId, userOrg.OrganizationId)).ToList();

            var hasApplicationUserPermission = permissions.Contains(AdministrationPermissions.ApplicationUser);
            var hasBlacklistPermission = permissions.Contains(BasicPermissions.Blacklist);

            var usersProfile = User.Identity.GetUserId() == user.Id;

            if (hasApplicationUserPermission)
            {
                var roles = await GetUserRolesAsync(user.Id);
                model.Roles = _mapper.Map<IEnumerable<ApplicationRoleMiniViewModel>>(roles);
            }

            if (!hasApplicationUserPermission && !usersProfile)
            {
                model.BirthDay = BirthdayDateTimeHelper.RemoveYear(model.BirthDay);
                model.PhoneNumber = null;
            }

            if ((hasBlacklistPermission || usersProfile) && _blacklistService.TryFindActiveBlacklistUserEntry(user.BlacklistEntries, out var blacklistUserDto))
            {
                model.BlacklistEntry = _mapper.Map<BlacklistUserDto, BlacklistUserViewModel>(blacklistUserDto);
            }
        }

        [HttpPut]
        [Route("ConfirmUser")]
        [PermissionAuthorize(Permission = AdministrationPermissions.ApplicationUser)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [AllowPersonalAccessToken]
        public async Task<IActionResult> ConfirmUser(string id)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = User.Identity.GetOrganizationId(),
                UserId = User.Identity.GetUserId()
            };

            try
            {
                await _administrationUsersService.ConfirmNewUserAsync(id, userAndOrg);
                return Ok();
            }
            catch (UserAdministrationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [Route("GetUserProfile/{id}")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserProfileViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserProfile(string id)
        {
            var user = await _applicationUserRepository
                .Get(e => e.Id == id,
                    includeProperties:
                    "Roles,ManagedUsers,Manager,Room,Room.RoomType,Room.Floor,Room.Floor.Office,RoomToConfirm,RoomToConfirm.RoomType,RoomToConfirm.Floor,RoomToConfirm.Floor.Office,Projects,Organization,Certificates,WorkingHours,Skills,QualificationLevel,Exams,Settings")
                .FirstOrDefaultAsync();

            if (user == null)
            {
                return StatusCode(404, new[]
                {
                    string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName)
                });
            }

            var model = new ApplicationUserProfileViewModel
            {
                Id = user.Id,
                PersonalInfo = await MapPersonalInfoAsync(user),
                JobInfo = await MapJobInfoAsync(user),
                OfficeInfo = MapOfficeInfo(user),
                ShroomsInfo = MapShroomsInfo(user)
            };

            return Ok(model);
        }

        [Route("GetUserProfile/{id}/Personal")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserPersonalInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserPersonalInfo(string id)
        {
            if (!(await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser) || id == User.Identity.GetUserId()))
            {
                return StatusCode(403);
            }

            var user = await _applicationUserRepository.GetByIdAsync(id);
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            var model = await MapPersonalInfoAsync(user);

            return Ok(model);
        }

        [Route("GetUserProfile/{id}/Job")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserJobInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserJobInfo(string id)
        {
            if (!(await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser) || id == User.Identity.GetUserId()))
            {
                return StatusCode(403);
            }

            var user = await _applicationUserRepository.Get(u => u.Id == id, includeProperties: WebApiConstants.PropertiesForUserJobInfo).FirstOrDefaultAsync();
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            var model = await MapJobInfoAsync(user);
            var orgId = GetUserAndOrganization().OrganizationId;

            model.JobPositions = await _jobPositionsRepository
                .Get(p => p.OrganizationId == orgId)
                .Select(p => new JobPositionViewModel
                {
                    Id = p.Id,
                    Title = p.Title,
                    IsSelected = p.Id == user.JobPositionId
                })
                .OrderBy(p => p.Title)
                .ToListAsync();

            return Ok(model);
        }

        [Route("GetUserProfile/{id}/Office")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserOfficeInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserOfficeInfo(string id)
        {
            if (!(await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser) || id == User.Identity.GetUserId()))
            {
                return StatusCode(403);
            }

            var user = await _applicationUserRepository.Get(u => u.Id == id, includeProperties: WebApiConstants.PropertiesForUserOfficeInfo).FirstOrDefaultAsync();
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            var model = MapOfficeInfo(user);
            return Ok(model);
        }

        [Route("GetUserProfile/{id}/Shrooms")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]
        [ProducesResponseType(typeof(ApplicationUserShroomsInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserShroomsInfo(string id)
        {
            if (!(await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser) || id == User.Identity.GetUserId()))
            {
                return StatusCode(403);
            }

            var user = await _applicationUserRepository.Get(u => u.Id == id, includeProperties: "Settings").FirstOrDefaultAsync();
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            var model = MapShroomsInfo(user);

            return Ok(model);
        }

        [Route("GetProfile")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(typeof(ApplicationUserProfileViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetProfile()
        {
            return await GetUserProfile(User.Identity.GetUserId());
        }

        [Route("GetProfile/Personal")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(typeof(ApplicationUserPersonalInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetPersonalInfo()
        {
            return await GetUserPersonalInfo(User.Identity.GetUserId());
        }

        [Route("GetProfile/Job")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(typeof(ApplicationUserJobInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetJobInfo()
        {
            return await GetUserJobInfo(User.Identity.GetUserId());
        }

        [Route("GetProfile/Office")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(typeof(ApplicationUserOfficeInfoViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetOfficeInfo()
        {
            return await GetUserOfficeInfo(User.Identity.GetUserId());
        }

        [Route("GetPartTimeHoursOptions")]
        [AllowAnonymous]
        public Array GetPartTimeHoursOptions()
        {
            return Enum.GetValues(typeof(PartTimeHoursOptions));
        }

        // The profile writes below let an administrator edit anyone, and check that inside the action, where the
        // token guard cannot see it. Email and roles decide who gets in, so no token may call them.
        [HttpPut]
        [Route("PutExams")]
        [DisallowPersonalAccessToken]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PutExams(ApplicationUserExamsPostModel userExams)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var currentUserId = GetUserAndOrganization().UserId;
            var isAdministrator = await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser);
            if (!isAdministrator && userExams.UserId != currentUserId)
            {
                return BadRequest();
            }

            var applicationUser = await _applicationUserRepository.Get(u => u.Id == userExams.UserId, includeProperties: "Exams").FirstOrDefaultAsync();
            if (applicationUser == null)
            {
                var errorMessage = string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName);
                return StatusCode(404, errorMessage);
            }

            applicationUser.Exams = await _examsRepository.Get(e => userExams.ExamIds.Contains(e.Id)).ToListAsync();
            _applicationUserRepository.Update(applicationUser);
            await _unitOfWork.SaveAsync();

            return Ok();
        }

        [ValidationFilter]
        [Route("PutJobInfo")]
        [HttpPut]
        [DisallowPersonalAccessToken]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PutJobInfo(ApplicationUserPutJobInfoViewModel model)
        {
            var userOrg = GetUserAndOrganization();
            var editorIsAdministrator = await _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.ApplicationUser);
            if (editorIsAdministrator && !model.EmploymentDate.HasValue)
            {
                return BadRequest();
            }

            if (!(editorIsAdministrator || model.Id == User.Identity.GetUserId()))
            {
                return StatusCode(403);
            }

            // Job info (manager, job title, working hours) only applies to people on the employee list,
            // and to new users filling in their profile before they are confirmed.
            if (!editorIsAdministrator && !User.IsInRole(Roles.NewUser) && !await _permissionService.UserHasPermissionAsync(userOrg, BasicPermissions.EmployeeList))
            {
                return StatusCode(403);
            }

            var validatedModelInfo = await ValidateModelInfoAsync(model);
            if (validatedModelInfo != null)
            {
                return validatedModelInfo;
            }

            var applicationUser = await _applicationUserRepository.Get(u => u.Id == model.Id, includeProperties: "Projects,Skills,WorkingHours").FirstOrDefaultAsync();

            if (!editorIsAdministrator)
            {
                model.EmploymentDate = applicationUser?.EmploymentDate;
            }

            if (applicationUser == null)
            {
                return StatusCode(404, string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName));
            }

            // The form sends the current roles back on every save, so only a real change needs the role permission.
            var rolesChange = editorIsAdministrator && model.RoleIds != null && await RolesDifferAsync(applicationUser, model.RoleIds);
            if (rolesChange && !await _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Role))
            {
                return StatusCode(403);
            }

            _mapper.Map(model, applicationUser);

            applicationUser.Skills = await _skillsRepository.Get(s => model.SkillIds.Contains(s.Id)).ToListAsync();

            if (applicationUser.WorkingHours?.OrganizationId == 0)
            {
                applicationUser.WorkingHours.OrganizationId = GetUserAndOrganization().OrganizationId;
            }

            if (rolesChange)
            {
                await UpdateRolesAsync(applicationUser, model.RoleIds);
            }

            await _projectService.AddProjectsToUserAsync(applicationUser.Id, model.ProjectIds, userOrg);

            await _unitOfWork.SaveAsync();
            _permissionsCache.TryRemoveEntry(applicationUser.Id);

            if (rolesChange)
            {
                await _kudosService.RemoveWelcomeKudosWithoutPermissionAsync(new[] { applicationUser.Id }, userOrg.OrganizationId);
            }

            return Ok();
        }

        private async Task<IActionResult> ValidateModelInfoAsync(ApplicationUserPutJobInfoViewModel model)
        {
            if (model.ManagerId != null)
            {
                var manager = await _applicationUserRepository.GetByIdAsync(model.ManagerId);
                if (manager == null || !await _userManager.IsInRoleAsync(manager, Roles.Manager))
                {
                    return StatusCode(404, string.Format(Resources.Common.DoesNotExist + " Id: {1}", Resources.Models.ApplicationUser.ApplicationUser.Manager, model.ManagerId));
                }

                if (!await _projectService.ValidateManagerIdAsync(model.Id, model.ManagerId))
                {
                    return BadRequest(Resources.Common.WrongManager);
                }
            }

            if (model.QualificationLevelId == null)
            {
                return null;
            }

            var qualificationLevel = await _qualificationLevelRepository.GetByIdAsync(model.QualificationLevelId);
            if (qualificationLevel == null)
            {
                return StatusCode(404, string.Format(Resources.Common.DoesNotExist + " Id: {1}", Resources.Models.ApplicationUser.ApplicationUser.QualificationLevelName, model.QualificationLevelId));
            }

            return null;
        }

        [Route("PutPersonalInfo")]
        [ValidationFilter]
        [HttpPut]
        [DisallowPersonalAccessToken]
        public async Task<IActionResult> PutPersonalInfo(ApplicationUserPutPersonalInfoViewModel model)
        {
            var validatedModel = await ValidateModelAsync(model);
            if (validatedModel != null)
            {
                return validatedModel;
            }

            var userOrg = GetUserAndOrganization();
            var user = await _applicationUserRepository.GetByIdAsync(model.Id);

            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            var isAdmin = await HasPermissionAsync(userOrg, AdministrationPermissions.ApplicationUser);
            var emailEdited = !string.Equals(user.Email, model.Email, StringComparison.OrdinalIgnoreCase);

            if ((user.FirstName != model.FirstName || user.LastName != model.LastName || emailEdited) && !isAdmin)
            {
                return StatusCode(403);
            }

            var normalizedEmail = _userManager.NormalizeEmail(model.Email);

            // Sign-in looks users up by UserName and NormalizedEmail. Only an admin's save moves them to Email, because users could
            // once store any address there. A non-address UserName such as "Admin" stays.
            var emailChanged = isAdmin && user.NormalizedEmail != normalizedEmail;
            var syncUserName = isAdmin && user.UserName?.Contains('@') == true;
            var userNameChanged = syncUserName && user.NormalizedUserName != normalizedEmail;

            // Soft-deleted users count: one restored by email must not share it with an active user.
            if ((emailEdited || emailChanged || userNameChanged) && await _userManager.Users
                .IgnoreQueryFilters()
                .AnyAsync(u => u.Id != user.Id
                    && (u.Email == model.Email || u.NormalizedEmail == normalizedEmail || (syncUserName && u.NormalizedUserName == normalizedEmail))))
            {
                return BadRequest(new[] { string.Format(Resources.Models.ApplicationUser.ApplicationUser.EmailAlreadyExsists) });
            }

            var previousPictureId = user.PictureId;

            // A picture is required only from people who may upload one; anyone else keeps the current picture.
            if (!await HasPermissionAsync(userOrg, BasicPermissions.Picture))
            {
                model.PictureId = previousPictureId;
            }
            else if (string.IsNullOrEmpty(model.PictureId))
            {
                return BadRequest(new[] { string.Format(Resources.Common.RequiredError, nameof(model.PictureId)) });
            }

            // Picture keys are public: a profile may only take a fresh upload, never a key another record uses.
            if (!string.IsNullOrEmpty(model.PictureId) && model.PictureId != previousPictureId
                && await _pictureService.IsInUseAsync(model.PictureId))
            {
                return BadRequest(new[] { "The picture is already used elsewhere; upload a new one." });
            }

            _mapper.Map(model, user);

            if (syncUserName)
            {
                user.UserName = model.Email;
            }

            if (isAdmin)
            {
                await _userManager.UpdateNormalizedEmailAsync(user);
                await _userManager.UpdateNormalizedUserNameAsync(user);
            }

            if (emailChanged)
            {
                // A Google or Microsoft login linked under the old address would still sign in; the new address links on its first sign-in.
                await _userManager.RemoveExternalLoginsAsync(user);
                user.GoogleEmail = null;
                user.FacebookEmail = null;
                user.MicrosoftEmail = null;
                user.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            _applicationUserRepository.Update(user);
            await _unitOfWork.SaveAsync();

            // After the save: the picture service deletes only pictures nothing references any more.
            if (!string.IsNullOrEmpty(previousPictureId) && previousPictureId != model.PictureId)
            {
                await _pictureService.RemoveImageAsync(previousPictureId, userOrg.OrganizationId);
            }

            if (!User.IsInRole(Roles.NewUser) || !await _userManager.IsInRoleAsync(user, Roles.FirstLogin))
            {
                return Ok();
            }

            await _userManager.RemoveFromRoleAsync(user, Roles.FirstLogin);

            await _administrationUsersService.NotifyAboutNewUserAsync(user, userOrg.OrganizationId);
            var requiresConfirmation = await _organizationService.RequiresUserConfirmationAsync(userOrg.OrganizationId);

            if (!requiresConfirmation)
            {
                await _administrationUsersService.ConfirmNewUserAsync(userOrg.UserId, userOrg);
            }

            var response = new { requiresConfirmation };

            return Ok(response);
        }

        private async Task<IActionResult> ValidateModelAsync(ApplicationUserPutPersonalInfoViewModel model)
        {
            if (!await CanAccessAsync(model))
            {
                return StatusCode(403);
            }

            if (model.BirthDay != null)
            {
                if (model.BirthDay.Value.Year < WebApiConstants.LowestBirthdayYear)
                {
                    return BadRequest(new[] { string.Format(Resources.Common.BirthdayDateIsTooOld) });
                }

                if (model.BirthDay > DateTime.UtcNow)
                {
                    return BadRequest(new[] { string.Format(Resources.Common.BirthdayDateValidationError) });
                }
            }

            if (!await _organizationService.IsOrganizationHostValidAsync(model.Email, HttpContext.GetRequestedTenant()))
            {
                return BadRequest(new[] { string.Format(Resources.Models.ApplicationUser.ApplicationUser.WrongEmailDomain) });
            }

            return null;
        }

        [Route("PutOfficeInfo")]
        [ValidationFilter]
        [HttpPut]
        [DisallowPersonalAccessToken]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PutOfficeInfo(ApplicationUserPutOfficeInfoViewModel model)
        {
            var userId = GetUserAndOrganization().UserId;
            var isUserAdmin = await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser);
            if (!isUserAdmin && userId != model.Id)
            {
                return StatusCode(403);
            }

            if (model.RoomId.HasValue)
            {
                var room = await _roomRepository.GetByIdAsync(model.RoomId.Value);
                if (room == null)
                {
                    return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist + " Id: " + model.RoomId, Resources.Models.Room.Room.EntityName) });
                }
            }

            var user = await _applicationUserRepository.GetByIdAsync(model.Id);
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            if (user.RoomId != model.RoomId)
            {
                user.RoomId = model.RoomId;
                user.SittingPlacesChanged++;
            }

            _applicationUserRepository.Update(user);
            await _unitOfWork.SaveAsync();

            return Ok();
        }

        [HttpPut]
        [Route("PutShroomsInfo")]
        [DisallowPersonalAccessToken]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> PutShroomsInfo(ApplicationUserShroomsInfoViewModel model)
        {
            if (!await CanAccessAsync(model))
            {
                return StatusCode(403);
            }

            var user = await _applicationUserRepository.Get(u => u.Id == model.Id, includeProperties: "Settings").FirstOrDefaultAsync();
            if (user == null)
            {
                return StatusCode(404, new[] { string.Format(Resources.Common.DoesNotExist, Resources.Models.ApplicationUser.ApplicationUser.EntityName) });
            }

            _mapper.Map(model, user);
            user.GetOrCreateSettings().DailyMailingHour = model.DailyMailingHour;

            _applicationUserRepository.Update(user);

            try
            {
                await _unitOfWork.SaveAsync();
            }
            catch (DbUpdateException e) when (e.IsUserSettingsKeyViolation())
            {
                return BadRequestWithError(UserSettingsSaveExtensions.ConcurrentSave());
            }

            return Ok();
        }

        [Route("GetForAutoComplete")]
        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser)]
        public async Task<IEnumerable<ApplicationUserAutoCompleteViewModel>> GetForAutoComplete(string s, int pageSize = WebApiConstants.DefaultAutocompleteListSize)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return new List<ApplicationUserAutoCompleteViewModel>();
            }

            var newUserRoleId = await _roleService.GetRoleIdByNameAsync(Roles.NewUser);

            s = s.ToLowerInvariant();
            var users = await _applicationUserRepository
                .Get(u => u.UserName.ToLower().StartsWith(s)
                          || (u.FirstName != null && u.FirstName.ToLower().StartsWith(s))
                          || (u.LastName != null && u.LastName.ToLower().StartsWith(s))
                          || (u.FirstName != null && u.LastName != null && (u.FirstName.ToLower() + " " + u.LastName.ToLower()).StartsWith(s)))
                .Where(_roleService.ExcludeUsersWithRole(newUserRoleId))
                .OrderBy(u => u.Id)
                .ToPagedListAsync(1, pageSize);

            return _mapper.Map<IEnumerable<ApplicationUserAutoCompleteViewModel>>(users);
        }

        [HttpGet]
        [Route("GetManagersForAutoComplete")]
        [PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "userId")]
        public async Task<IEnumerable<ApplicationUserAutoCompleteViewModel>> GetManagersForAutoComplete(string s, string userId = null, int pageSize = WebApiConstants.DefaultAutocompleteListSize, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return new List<ApplicationUserAutoCompleteViewModel>();
            }

            if (string.IsNullOrWhiteSpace(userId))
            {
                userId = User.Identity.GetUserId();
            }

            s = s.ToLowerInvariant();

            // Filtered in SQL rather than through UserManager.GetUsersInRoleAsync, which loads
            // every manager and cannot be cancelled.
            var isManager = _roleService.OnlyUsersWithRoleName(Roles.Manager);

            if (WebApiConstants.OrganizationManagerUsername.Equals(User.Identity.Name, StringComparison.InvariantCultureIgnoreCase))
            {
                var managersWithMantas = await _applicationUserRepository
                    .Get(m => m.UserName.ToLower().StartsWith(s)
                                                                               || (m.FirstName != null && m.FirstName.ToLower().StartsWith(s))
                                                                               || (m.LastName != null && m.LastName.ToLower().StartsWith(s))
                                                                               || (m.FirstName != null && m.LastName != null && (m.FirstName.ToLower() + " " + m.LastName.ToLower()).StartsWith(s)))
                    .Where(isManager)
                    .OrderBy(u => u.Id)
                    .ToPagedListAsync(1, pageSize, null, cancellationToken);

                return _mapper.Map<IEnumerable<ApplicationUserAutoCompleteViewModel>>(managersWithMantas);
            }

            var managers = await _applicationUserRepository
                .Get(m => m.Id != userId && (m.UserName.ToLower().StartsWith(s)
                                                                                               || (m.FirstName != null && m.FirstName.ToLower().StartsWith(s))
                                                                                               || (m.LastName != null && m.LastName.ToLower().StartsWith(s))
                                                                                               || (m.FirstName != null && m.LastName != null &&
                                                                                                   (m.FirstName.ToLower() + " " + m.LastName.ToLower()).StartsWith(s))))
                .Where(isManager)
                .OrderBy(u => u.Id)
                .ToPagedListAsync(1, pageSize, null, cancellationToken);

            return _mapper.Map<IEnumerable<ApplicationUserAutoCompleteViewModel>>(managers);
        }

        [HttpPut]
        [Route("CompleteTutorial")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> SetUserTutorialStatusToComplete()
        {
            await _administrationUsersService.SetUserTutorialStatusToCompleteAsync(GetUserAndOrganization().UserId);
            return Ok();
        }

        [HttpGet]
        [Route("TutorialStatus")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserTutorialStatus()
        {
            var tutorialStatus = await _administrationUsersService.GetUserTutorialStatusAsync(GetUserAndOrganization().UserId);
            return Ok(tutorialStatus);
        }

        private async Task<IEnumerable<ApplicationRole>> GetUserRolesAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return Enumerable.Empty<ApplicationRole>();
            var roleNames = await _userManager.GetRolesAsync(user);
            return await _rolesRepository.Get(r => roleNames.Contains(r.Name)).ToListAsync();
        }

        public async Task<ApplicationUserPersonalInfoViewModel> MapPersonalInfoAsync(ApplicationUser user)
        {
            var personalInfo = _mapper.Map<ApplicationUserPersonalInfoViewModel>(user);

            var canAccessFullProfile = await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser) || User.Identity.GetUserId() == user.Id;

            if (!canAccessFullProfile && !personalInfo.ShowBirthDay)
            {
                personalInfo.ShowableBirthDay = personalInfo.BirthDay != null ? $"****-{personalInfo.BirthDay?.ToString("MM-dd")}" : "";
                personalInfo.BirthDay = null;
            }

            return personalInfo;
        }

        private async Task<ApplicationUserJobInfoViewModel> MapJobInfoAsync(ApplicationUser user)
        {
            var jobInfo = _mapper.Map<ApplicationUserJobInfoViewModel>(user);
            var roleNames = await _userManager.GetRolesAsync(user);
            var roles = await _rolesRepository.Get(r => roleNames.Contains(r.Name)).ToListAsync();
            jobInfo.Roles = _mapper.Map<IEnumerable<ApplicationRoleMiniViewModel>>(roles);

            return jobInfo;
        }

        private ApplicationUserOfficeInfoViewModel MapOfficeInfo(ApplicationUser user)
        {
            var officeInfo = _mapper.Map<ApplicationUserOfficeInfoViewModel>(user);
            return officeInfo;
        }

        private ApplicationUserShroomsInfoViewModel MapShroomsInfo(ApplicationUser user)
        {
            return _mapper.Map<ApplicationUserShroomsInfoViewModel>(user);
        }

        private async Task<bool> CanAccessAsync(ApplicationUserBaseViewModel model)
        {
            return User.Identity.GetUserId() == model.Id || await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.ApplicationUser);
        }
    }
}
