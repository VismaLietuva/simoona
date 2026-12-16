using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.FilterPresets;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Domain.Services.FilterPresets;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.FilterPresets;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Shrooms.Presentation.Api.Controllers
{
    [Route("FilterPreset")]
    [Authorize]
    public class FilterPresetController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IFilterPresetService _filterPresetService;

        public FilterPresetController(IMapper mapper, IFilterPresetService filterPresetService)
        {
            _mapper = mapper;
            _filterPresetService = filterPresetService;
        }

        [HttpPost]
        [Route("Update")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Event)]
        [ProducesResponseType(typeof(UpdatedFilterPresetViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> Update(ManageFilterPresetViewModel manageViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                var updateDto = _mapper.Map<ManageFilterPresetViewModel, ManageFilterPresetDto>(manageViewModel);

                updateDto.UserOrg = GetUserAndOrganization();

                var updatedDto = await _filterPresetService.UpdateAsync(updateDto);
                var updatedViewModel = _mapper.Map<UpdatedFilterPresetDto, UpdatedFilterPresetViewModel>(updatedDto);

                return Ok(updatedViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("GetPresetsForPage")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Event)]
        [ProducesResponseType(typeof(IEnumerable<FilterPresetViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetPresets(PageType pageType)
        {
            try
            {
                var presets = await _filterPresetService.GetPresetsForPageAsync(pageType, GetOrganizationId());
                var presetsViewModel = _mapper.Map<IEnumerable<FilterPresetDto>, IEnumerable<FilterPresetViewModel>>(presets);

                return Ok(presetsViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }


        [HttpGet]
        [Route("GetFilters")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Event)]
        [ProducesResponseType(typeof(IEnumerable<FiltersViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetFilters([FromQuery] FilterType[] filterTypes)
        {
            try
            {
                var filtersDto = await _filterPresetService.GetFiltersAsync(filterTypes, GetOrganizationId());
                var filtersViewModel = _mapper.Map<IEnumerable<FiltersDto>, IEnumerable<FiltersViewModel>>(filtersDto);

                return Ok(filtersViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }
    }
}
