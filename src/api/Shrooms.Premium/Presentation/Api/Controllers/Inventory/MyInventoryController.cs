using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;
using Shrooms.Premium.Domain.Services.Inventory;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Premium.Presentation.Api.Controllers.Inventory
{
    [Authorize]
    [Route("Inventory/Mine")]
    [PermissionAuthorize(Permission = BasicPermissions.Inventory)]
    public class MyInventoryController : InventoryControllerBase
    {
        private readonly IInventoryAssetService _assetService;

        public MyInventoryController(IInventoryAssetService assetService)
        {
            _assetService = assetService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<InventoryMyAssetDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Mine(CancellationToken cancellationToken = default)
        {
            return Ok(await _assetService.GetMineAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpGet]
        [Route("PendingCount")]
        [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
        public async Task<IActionResult> PendingCount(CancellationToken cancellationToken = default)
        {
            return Ok(await _assetService.GetMyPendingCountAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpPost]
        [Route("{id:int}/Confirm")]
        public Task<IActionResult> Confirm(int id)
        {
            return GuardedAsync(() => _assetService.ConfirmAsync(id, GetUserAndOrganization()));
        }
    }
}
