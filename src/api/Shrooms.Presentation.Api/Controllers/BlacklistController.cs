using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.BlacklistUsers;
using Shrooms.Contracts.Exceptions;
using Shrooms.Domain.Services.BlacklistUsers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.WebViewModels.Models.BlacklistUsers;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [Route("Blacklist")]
    public class BlacklistController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IBlacklistService _blacklistService;

        public BlacklistController(IMapper mapper, IBlacklistService blacklistService)
        {
            _mapper = mapper;
            _blacklistService = blacklistService;
        }

        [HttpPost]
        [Route("")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Blacklist)]
        [ProducesResponseType(typeof(CreateBlacklistUserViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddToBlacklist(CreateBlacklistUserViewModel createViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                var createDto = _mapper.Map<CreateBlacklistUserViewModel, CreateBlacklistUserDto>(createViewModel);

                await _blacklistService.CreateAsync(createDto, GetUserAndOrganization());

                return Ok(createViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [Route("")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Blacklist)]
        [ProducesResponseType(typeof(UpdateBlacklistUserViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> UpdateBlacklist([FromQuery] UpdateBlacklistUserViewModel updateViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                var updateDto = _mapper.Map<UpdateBlacklistUserViewModel, UpdateBlacklistUserDto>(updateViewModel);

                await _blacklistService.UpdateAsync(updateDto, GetUserAndOrganization());

                return Ok(updateViewModel);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [Route("{id}/Cancel")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Blacklist)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> CancelBlacklist(string id)
        {
            try
            {
                await _blacklistService.CancelAsync(id, GetUserAndOrganization());

                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("{id}")]
        [PermissionAuthorize(Permission = BasicPermissions.Blacklist)]
        [ProducesResponseType(typeof(BlacklistUserViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetActiveBlacklist(string id)
        {
            var blacklistUserDto = await _blacklistService.GetAsync(id, GetUserAndOrganization());

            if (blacklistUserDto == null)
            {
                return NotFound();
            }

            var blacklistUserViewModel = _mapper.Map<BlacklistUserDto, BlacklistUserViewModel>(blacklistUserDto);

            return Ok(blacklistUserViewModel);
        }

        [HttpGet]
        [Route("{id}/History")]
        [ProducesResponseType(typeof(IEnumerable<BlacklistUserViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetBlacklistHistory(string id)
        {
            try
            {
                var blacklistUserDtos = await _blacklistService.GetAllExceptActiveAsync(id, GetUserAndOrganization());
                var blacklistUserViewModels = _mapper.Map<IEnumerable<BlacklistUserDto>, IEnumerable<BlacklistUserViewModel>>(blacklistUserDtos);

                return Ok(blacklistUserViewModels);
            }
            catch (ValidationException)
            {
                return StatusCode(403);
            }
        }
    }
}
