using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MapsterMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Kudos;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.ViewModels;
using Shrooms.Contracts.ViewModels.Wall.Likes;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Presentation.Common.Controllers.Wall;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Helpers;
using Shrooms.Presentation.WebViewModels.Models.KudosTypes;
using Shrooms.Presentation.WebViewModels.Models.Users.Kudos;
using X.PagedList;

namespace Shrooms.Presentation.Common.Controllers.Kudos
{
    [Authorize]
    public class KudosController : BaseController
    {
        private const int FirstPage = 1;

        private readonly IMapper _mapper;
        private readonly IKudosService _kudosService;
        private readonly IKudosExportService _kudosExportService;
        private readonly IKudosCelebrationService _kudosCelebrationService;
        private readonly IPermissionService _permissionService;

        public KudosController(
            IMapper mapper,
            IKudosService kudosService,
            IKudosExportService kudosExportService,
            IKudosCelebrationService kudosCelebrationService,
            IPermissionService permissionService)
        {
            _mapper = mapper;
            _kudosService = kudosService;
            _kudosExportService = kudosExportService;
            _kudosCelebrationService = kudosCelebrationService;
            _permissionService = permissionService;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        public async Task<PagedViewModel<KudosLogViewModel>> GetKudosLogs([FromQuery] KudosLogsFilterViewModel filter)
        {
            var filterDto = _mapper.Map<KudosLogsFilterViewModel, KudosLogsFilterDto>(filter);
            SetOrganizationAndUser(filterDto);
            var kudosLogsEntriesDto = await _kudosService.GetKudosLogsAsync(filterDto);
            var kudosLogsViewModel = _mapper.Map<IEnumerable<MainKudosLogDto>, IEnumerable<KudosLogViewModel>>(kudosLogsEntriesDto.KudosLogs).ToList();

            var pagedKudosLogs = new PagedViewModel<KudosLogViewModel>
            {
                PagedList = new StaticPagedList<KudosLogViewModel>(
                    kudosLogsViewModel.Skip((FirstPage - 1) * BusinessLayerConstants.MaxKudosLogsPerPage).Take(BusinessLayerConstants.MaxKudosLogsPerPage),
                    FirstPage, BusinessLayerConstants.MaxKudosLogsPerPage, kudosLogsViewModel.Count),
                ItemCount = kudosLogsEntriesDto.TotalKudosCount,
                PageSize = BusinessLayerConstants.MaxKudosLogsPerPage
            };
            return pagedKudosLogs;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(typeof(PagedViewModel<KudosUserLogViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserKudosLogs(string userId, int page = 1, [FromQuery] string[] filteringType = null)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var canViewHiddenComments = await CanViewHiddenKudosCommentsAsync(userId);
            var kudosLogsEntriesDto = await _kudosService.GetUserKudosLogsAsync(userId, page, GetUserAndOrganization().OrganizationId, canViewHiddenComments, filteringType);
            var userKudosLogsViewModel = _mapper.Map<IEnumerable<KudosUserLogDto>, IEnumerable<KudosUserLogViewModel>>(kudosLogsEntriesDto.KudosLogs).ToList();
            var pagedKudosLogs = new PagedViewModel<KudosUserLogViewModel>
            {
                PagedList = new StaticPagedList<KudosUserLogViewModel>(
                    userKudosLogsViewModel.Skip((FirstPage - 1) * BusinessLayerConstants.MaxKudosLogsPerPage).Take(BusinessLayerConstants.MaxKudosLogsPerPage),
                    FirstPage, BusinessLayerConstants.MaxKudosLogsPerPage, userKudosLogsViewModel.Count),
                ItemCount = kudosLogsEntriesDto.TotalKudosCount,
                PageSize = BusinessLayerConstants.MaxKudosLogsPerPage
            };
            return Ok(pagedKudosLogs);
        }

        /// <summary>
        /// Returns the kudos the current user received since they were last shown any ("while you were away").
        /// </summary>
        /// <response code="200">The newest entries, the points of everything that arrived, and the time of this read. Empty when there is nothing new, the user switched the celebration off, or this is their first visit</response>
        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(typeof(KudosCelebrationViewModel), StatusCodes.Status200OK)]
        public async Task<KudosCelebrationViewModel> GetCelebration(CancellationToken cancellationToken = default)
        {
            var celebration = await _kudosCelebrationService.GetAsync(GetUserAndOrganization(), cancellationToken);

            return new KudosCelebrationViewModel
            {
                Entries = _mapper.Map<IEnumerable<KudosUserLogDto>, IEnumerable<KudosUserLogViewModel>>(celebration.Entries),
                Points = celebration.Points,
                AsOf = celebration.AsOf,
                IsFirstVisit = celebration.IsFirstVisit
            };
        }

        /// <summary>
        /// Records that the current user has been shown their kudos up to a moment, so no browser shows them again.
        /// </summary>
        /// <param name="seen">The asOf of the celebration that was shown</param>
        /// <response code="204">Recorded, or already recorded up to a later moment</response>
        /// <response code="400">No time was sent</response>
        [HttpPut]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> MarkCelebrationSeen([FromBody] KudosCelebrationSeenViewModel seen)
        {
            if (!ModelState.IsValid || seen?.SeenAt == null)
            {
                return BadRequest(ModelState);
            }

            try
            {
                await _kudosCelebrationService.MarkSeenAsync(seen.SeenAt.Value, GetUserAndOrganization());
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }

            return NoContent();
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<KudosTypeViewModel>> GetKudosTypesForFilter()
        {
            var types = new List<KudosTypeViewModel>
            {
                new KudosTypeViewModel
                {
                    Hidden = false,
                    Id = 0,
                    Name = BusinessLayerConstants.KudosStatusAllFilter,
                    Value = 0
                }
            };

            foreach (var type in await GetKudosTypes())
            {
                types.Add(type);
            }

            return types;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public IEnumerable<string> GetKudosStatuses()
        {
            var statuses = new List<string> { BusinessLayerConstants.KudosStatusAllFilter };

            foreach (var status in Enum.GetNames(typeof(KudosStatus)))
            {
                statuses.Add(status);
            }

            return statuses;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<string>> GetKudosFilteringTypes()
        {
            var statuses = new List<string> { BusinessLayerConstants.KudosFilteringTypeAllFilter };
            var kudosTypeDto = await _kudosService.GetKudosTypesAsync(GetUserAndOrganization());
            return statuses.Concat(kudosTypeDto.Select(s => s.Name));
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<KudosPieChartSliceViewModel>> KudosPieChartData(string userId = null)
        {
            userId = GetUserIdIfNull(userId);

            var pieChartDto = await _kudosService.GetKudosPieChartDataAsync(GetUserAndOrganization().OrganizationId, userId);
            var result = _mapper.Map<IEnumerable<KudosPieChartSliceDto>, IEnumerable<KudosPieChartSliceViewModel>>(pieChartDto);
            return result;
        }

        [HttpGet]
        [PermissionAuthorize(AnyOf = new[] { BasicPermissions.Kudos, AdministrationPermissions.Kudos })]
        public async Task<IEnumerable<KudosTypeViewModel>> GetKudosTypes()
        {
            var kudosTypeDto = await _kudosService.GetKudosTypesAsync(GetUserAndOrganization());
            var kudosTypeViewModel = _mapper.Map<IEnumerable<KudosTypeDto>, IEnumerable<KudosTypeViewModel>>(kudosTypeDto);

            return kudosTypeViewModel;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<KudosTypeViewModel> GetSendKudosType()
        {
            var kudosTypeDto = await _kudosService.GetSendKudosTypeAsync(GetUserAndOrganization());
            return _mapper.Map<KudosTypeDto, KudosTypeViewModel>(kudosTypeDto);
        }

        [HttpGet]
        [PermissionAuthorize(AnyOf = new[] { BasicPermissions.Kudos, AdministrationPermissions.Kudos })]
        [ProducesResponseType(typeof(KudosTypeViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> EditType(int id)
        {
            if (id < 1)
            {
                return BadRequest();
            }

            try
            {
                var dto = await _kudosService.GetKudosTypeAsync(id, GetUserAndOrganization());
                var result = _mapper.Map<KudosTypeDto, KudosTypeViewModel>(dto);

                return Ok(result);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> EditType([FromBody] KudosTypeViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var dto = _mapper.Map<KudosTypeViewModel, KudosTypeDto>(model);
            SetOrganizationAndUser(dto);

            try
            {
                await _kudosService.UpdateKudosTypeAsync(dto);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPost]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [AllowPersonalAccessToken]
        public async Task<IActionResult> CreateType([FromBody] NewKudosTypeViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var dto = _mapper.Map<NewKudosTypeViewModel, NewKudosTypeDto>(model);
            SetOrganizationAndUser(dto);

            try
            {
                await _kudosService.CreateKudosTypeAsync(dto);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut("{id}")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveType(int id)
        {
            if (id < 1)
            {
                return BadRequest();
            }

            try
            {
                await _kudosService.RemoveKudosTypeAsync(id, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IActionResult> GetKudosTypeId(string kudosTypeName)
        {
            var typeId = await _kudosService.GetKudosTypeIdAsync(kudosTypeName);
            return Ok(new { kudosTypeId = typeId });
        }

        [HttpPost]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [InvalidatesWidgetCache(WidgetCacheTag.WallWidgets)]
        public async Task<IActionResult> AddKudosLog([FromBody] AddKudosLogViewModel kudosLog)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(Resources.Models.Kudos.Kudos.KudosifyModalError);
            }

            var kudosLogDto = _mapper.Map<AddKudosLogViewModel, AddKudosLogDto>(kudosLog);
            SetOrganizationAndUser(kudosLogDto);
            try
            {
                if (kudosLog.TotalPointsPerReceiver.HasValue &&
                    await _permissionService.UserHasPermissionAsync(GetUserAndOrganization(), AdministrationPermissions.Kudos))
                {
                    await _kudosService.AddKudosLogAsync(kudosLogDto, kudosLog.TotalPointsPerReceiver.Value);
                }
                else
                {
                    await _kudosService.AddKudosLogAsync(kudosLogDto);
                }

                return Ok();
            }
            catch (UnauthorizedException)
            {
                return Unauthorized();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPost]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [InvalidatesWidgetCache(WidgetCacheTag.WallWidgets)]
        [AllowPersonalAccessToken]
        public async Task<IActionResult> ApproveKudos(int id)
        {
            try
            {
                await _kudosService.ApproveKudosAsync(id, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPost]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [AllowPersonalAccessToken]
        public async Task<IActionResult> RejectKudos([FromBody] KudosRejectViewModel kudosRejectModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            var kudosRejectDto = _mapper.Map<KudosRejectViewModel, KudosRejectDto>(kudosRejectModel);
            SetOrganizationAndUser(kudosRejectDto);

            try
            {
                await _kudosService.RejectKudosAsync(kudosRejectDto);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<UserKudosViewModel> GetUserKudosInformationById(string id = null)
        {
            id = GetUserIdIfNull(id);

            var userKudosDto = await _kudosService.GetUserKudosInformationByIdAsync(id, GetUserAndOrganization().OrganizationId);
            var userKudosViewModel = _mapper.Map<UserKudosDto, UserKudosViewModel>(userKudosDto);

            var monthlyStatistics = await _kudosService.GetMonthlyKudosStatisticsAsync(id);
            userKudosViewModel.SentKudos = monthlyStatistics[0];
            userKudosViewModel.AvailableKudos = monthlyStatistics[1];

            return userKudosViewModel;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(typeof(IEnumerable<UserKudosInformationViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetApprovedKudosList(string id = null)
        {
            id = GetUserIdIfNull(id);

            try
            {
                var canViewHiddenComments = await CanViewHiddenKudosCommentsAsync(id);
                var userKudosInformationDto = await _kudosService.GetApprovedKudosListAsync(id, GetUserAndOrganization().OrganizationId, canViewHiddenComments);
                var result = _mapper.Map<IEnumerable<UserKudosInformationDto>, IEnumerable<UserKudosInformationViewModel>>(userKudosInformationDto);
                return Ok(result);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<WallKudosLogViewModel>> GetLastKudosLogRecords(int? take = null, int? beforeId = null, CancellationToken cancellationToken = default)
        {
            var userAndOrg = GetUserAndOrganization();
            var count = Math.Clamp(take ?? BusinessLayerConstants.WallKudosLogCount, 1, BusinessLayerConstants.WallKudosLogMaxCount);
            var wallKudosLogsDto = await _kudosService.GetLastKudosLogsForWallAsync(userAndOrg, count, beforeId, cancellationToken);
            return _mapper.Map<IEnumerable<WallKudosLogDto>, IEnumerable<WallKudosLogViewModel>>(wallKudosLogsDto);
        }

        [HttpPut]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [InvalidatesWidgetCache(WidgetCacheTag.WallWidgets)]
        public async Task<IActionResult> Like([FromBody] AddLikeViewModel addLikeViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            var addLikeDto = _mapper.Map<AddLikeDto>(addLikeViewModel);

            try
            {
                await _kudosService.ToggleLikeAsync(addLikeDto, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<KudosBasicDataViewModel>> GetKudosStats(int months, int amount)
        {
            if (months <= 0 || amount <= 0)
            {
                throw new ArgumentOutOfRangeException();
            }

            var kudosStatsDto = await _kudosService.GetKudosStatsAsync(months, amount, GetUserAndOrganization().OrganizationId);
            var result = _mapper.Map<IEnumerable<KudosBasicDataDto>, IEnumerable<KudosBasicDataViewModel>>(kudosStatsDto);
            return result;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Kudos)]
        public async Task<IEnumerable<KudosListBasicDataViewModel>> GetKudosWidgetStats(int tabOneMonths, int tabOneAmount, int tabTwoMonths, int tabTwoAmount)
        {
            var result = new List<KudosListBasicDataViewModel>();
            if (tabOneMonths <= 0 || tabOneAmount <= 0 || tabTwoMonths <= 0 || tabTwoAmount <= 0)
            {
                throw new ArgumentOutOfRangeException();
            }

            result.Add(await CalculateStatsAsync(tabOneMonths, tabOneAmount));
            result.Add(await CalculateStatsAsync(tabTwoMonths, tabTwoAmount));
            return result;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        public async Task<IActionResult> GetKudosLogAsExcel([FromQuery] KudosLogsFilterViewModel filter)
        {
            var filterDto = _mapper.Map<KudosLogsFilterViewModel, KudosLogsFilterDto>(filter);
            SetOrganizationAndUser(filterDto);
            try
            {
                var export = await _kudosExportService.ExportToExcelAsync(filterDto);
                return File(export.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.FileName);
            }
            catch (ValidationException e)
            {
                return BadRequest(e.Message);
            }
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.Kudos)]
        [ProducesResponseType(typeof(WelcomeKudosViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetWelcomeKudos()
        {
            var welcomeKudos = await _kudosService.GetWelcomeKudosAsync();

            var result = _mapper.Map<WelcomeKudosDto, WelcomeKudosViewModel>(welcomeKudos);

            return Ok(result);
        }

        private async Task<KudosListBasicDataViewModel> CalculateStatsAsync(int months, int amount)
        {
            var kudosStatsDto = await _kudosService.GetKudosStatsAsync(months, amount, GetUserAndOrganization().OrganizationId);
            var stats = _mapper.Map<IEnumerable<KudosBasicDataDto>, IEnumerable<KudosBasicDataViewModel>>(kudosStatsDto);
            return new KudosListBasicDataViewModel
            {
                Users = stats,
                Months = months
            };
        }

        private string GetUserIdIfNull(string userId)
        {
            return userId ?? User.Identity.GetUserId();
        }

        private async Task<bool> CanViewHiddenKudosCommentsAsync(string logOwnerId)
        {
            var viewer = GetUserAndOrganization();
            return logOwnerId == viewer.UserId ||
                   await _permissionService.UserHasPermissionAsync(viewer, AdministrationPermissions.Kudos);
        }
    }
}
