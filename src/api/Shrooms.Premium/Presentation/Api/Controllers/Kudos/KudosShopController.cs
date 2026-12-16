using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Exceptions;
using Shrooms.Premium.DataTransferObjects.Models.Kudos;
using Shrooms.Premium.Domain.Services.KudosShop;
using Shrooms.Premium.Presentation.WebViewModels.KudosShop;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Premium.Presentation.Api.Controllers.Kudos
{
    [Authorize]
    [Route("KudosShop")]
    public class KudosShopController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IKudosShopService _kudosShopService;

        public KudosShopController(IMapper mapper, IKudosShopService kudosShopService)
        {
            _mapper = mapper;
            _kudosShopService = kudosShopService;
        }

        [HttpPost]
        [Route("Create")]
        [PermissionAuthorize(Permission = AdministrationPermissions.KudosShop)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> CreateItem(KudosShopItemViewModel kudosShopItemViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var createKudosShopItem = _mapper.Map<KudosShopItemViewModel, KudosShopItemDto>(kudosShopItemViewModel);
            SetOrganizationAndUser(createKudosShopItem);

            try
            {
                await _kudosShopService.CreateItemAsync(createKudosShopItem);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("Get")]
        [PermissionAuthorize(Permission = AdministrationPermissions.KudosShop)]
        [ProducesResponseType(typeof(KudosShopItemViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetItem(int id)
        {
            if (id <= 0)
            {
                return BadRequest("Invalid request");
            }

            try
            {
                var itemDto = await _kudosShopService.GetItemAsync(id, GetUserAndOrganization());
                var result = _mapper.Map<KudosShopItemDto, KudosShopItemViewModel>(itemDto);
                return Ok(result);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpGet]
        [Route("All")]
        [PermissionAuthorize(Permission = AdministrationPermissions.KudosShop)]
        [ProducesResponseType(typeof(IEnumerable<KudosShopItemViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetAllItems()
        {
            var userOrganization = GetUserAndOrganization();
            var allListDto = await _kudosShopService.GetAllItemsAsync(userOrganization);
            var result = _mapper.Map<IEnumerable<KudosShopItemDto>, IEnumerable<KudosShopItemViewModel>>(allListDto);
            return Ok(result);
        }

        [HttpPut]
        [Route("Update")]
        [PermissionAuthorize(Permission = AdministrationPermissions.KudosShop)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> UpdateItem(KudosShopItemViewModel kudosShopItemViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var kudosShopItem = _mapper.Map<KudosShopItemViewModel, KudosShopItemDto>(kudosShopItemViewModel);
            SetOrganizationAndUser(kudosShopItem);

            try
            {
                await _kudosShopService.UpdateItemAsync(kudosShopItem);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpDelete]
        [Route("Delete")]
        [PermissionAuthorize(Permission = AdministrationPermissions.KudosShop)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteItem(int id)
        {
            if (id <= 0)
            {
                return BadRequest("Invalid request");
            }

            try
            {
                await _kudosShopService.DeleteItemAsync(id, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }
    }
}
