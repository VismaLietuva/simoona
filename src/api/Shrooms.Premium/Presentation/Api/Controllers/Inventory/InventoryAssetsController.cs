using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.ViewModels;
using Shrooms.Domain.Extensions;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;
using Shrooms.Premium.Domain.Services.Inventory;
using Shrooms.Premium.Presentation.WebViewModels.Inventory;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Premium.Presentation.Api.Controllers.Inventory
{
    [Authorize]
    [Route("Inventory/Assets")]
    [PermissionAuthorize(Permission = AdministrationPermissions.Inventory)]
    public class InventoryAssetsController : InventoryControllerBase
    {
        private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        private readonly IInventoryAssetService _assetService;

        public InventoryAssetsController(IInventoryAssetService assetService)
        {
            _assetService = assetService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(PagedViewModel<InventoryAssetRowDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> List([FromQuery] InventoryAssetListingViewModel query, CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var args = query.ToArgs(GetUserAndOrganization());
            var page = await _assetService.GetPageAsync(args, cancellationToken);
            return Ok(page.ToPagedViewModel(page, args));
        }

        [HttpGet]
        [Route("Export")]
        public async Task<IActionResult> Export([FromQuery] InventoryAssetListingViewModel query, CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var file = await _assetService.ExportAsync(query.ToArgs(GetUserAndOrganization()), cancellationToken);
            return File(file.Content, ExcelContentType, file.FileName);
        }

        [HttpGet]
        [Route("Search")]
        [ProducesResponseType(typeof(IEnumerable<InventoryOptionDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Search([FromQuery] string s, CancellationToken cancellationToken = default)
        {
            return Ok(await _assetService.SearchAsync(s, GetUserAndOrganization(), cancellationToken));
        }

        [HttpGet]
        [Route("NextTag")]
        public async Task<IActionResult> NextTag(CancellationToken cancellationToken = default)
        {
            return Ok(new { Tag = await _assetService.GetNextTagAsync(GetUserAndOrganization(), cancellationToken) });
        }

        [HttpGet]
        [Route("{id:int}")]
        [ProducesResponseType(typeof(InventoryAssetDto), StatusCodes.Status200OK)]
        public Task<IActionResult> Get(int id, CancellationToken cancellationToken = default)
        {
            return GuardedAsync(() => _assetService.GetAsync(id, GetUserAndOrganization(), cancellationToken));
        }

        [HttpGet]
        [Route("{id:int}/History")]
        [ProducesResponseType(typeof(IEnumerable<InventoryEventDto>), StatusCodes.Status200OK)]
        public Task<IActionResult> History(int id, CancellationToken cancellationToken = default)
        {
            return GuardedAsync(() => _assetService.GetHistoryAsync(id, GetUserAndOrganization(), cancellationToken));
        }

        [HttpPost]
        public Task<IActionResult> Create([FromBody] InventoryAssetInputDto input)
        {
            return GuardedAsync(async () => new { Id = await _assetService.CreateAsync(input, GetUserAndOrganization()) });
        }

        [HttpPut]
        [Route("{id:int}")]
        public Task<IActionResult> Update(int id, [FromBody] InventoryAssetInputDto input)
        {
            return GuardedAsync(() => _assetService.UpdateAsync(id, input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("{id:int}")]
        public Task<IActionResult> Delete(int id)
        {
            return GuardedAsync(() => _assetService.DeleteAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("{id:int}/CheckOut")]
        public Task<IActionResult> CheckOut(int id, [FromBody] InventoryCheckOutDto input)
        {
            return GuardedAsync(() => _assetService.CheckOutAsync(id, input, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("{id:int}/CheckIn")]
        public Task<IActionResult> CheckIn(int id, [FromBody] InventoryCheckInDto input)
        {
            return GuardedAsync(() => _assetService.CheckInAsync(id, input, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("{id:int}/Notes")]
        public Task<IActionResult> AddNote(int id, [FromBody] InventoryNoteDto input)
        {
            return GuardedAsync(() => _assetService.AddNoteAsync(id, input.Note, GetUserAndOrganization()));
        }
    }
}
