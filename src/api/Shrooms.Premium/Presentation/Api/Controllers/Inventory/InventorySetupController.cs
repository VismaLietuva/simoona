using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    [Route("Inventory")]
    [PermissionAuthorize(Permission = AdministrationPermissions.Inventory)]
    public class InventorySetupController : InventoryControllerBase
    {
        private const long MaxImportSizeInBytes = 10 * 1024 * 1024;
        private const int MaxImportFiles = 10;

        private readonly IInventorySetupService _setupService;
        private readonly IInventoryImportService _importService;

        public InventorySetupController(IInventorySetupService setupService, IInventoryImportService importService)
        {
            _setupService = setupService;
            _importService = importService;
        }

        [HttpGet]
        [Route("Setup")]
        [ProducesResponseType(typeof(InventorySetupDto), StatusCodes.Status200OK)]
        public async Task<IActionResult> Setup(CancellationToken cancellationToken = default)
        {
            return Ok(await _setupService.GetAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpPost]
        [Route("Setup/Entries")]
        public Task<IActionResult> SaveEntry([FromBody] InventoryListEntryDto input)
        {
            return SavedAsync(_setupService.SaveEntryAsync(input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("Setup/Entries/{id:int}")]
        public Task<IActionResult> DeleteEntry(int id)
        {
            return GuardedAsync(() => _setupService.DeleteEntryAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("Setup/Statuses")]
        public Task<IActionResult> SaveStatus([FromBody] InventoryStatusInputDto input)
        {
            return SavedAsync(_setupService.SaveStatusAsync(input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("Setup/Statuses/{id:int}")]
        public Task<IActionResult> DeleteStatus(int id)
        {
            return GuardedAsync(() => _setupService.DeleteStatusAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("Setup/Fields")]
        public Task<IActionResult> SaveField([FromBody] InventoryFieldDto input)
        {
            return SavedAsync(_setupService.SaveFieldAsync(input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("Setup/Fields/{id:int}")]
        public Task<IActionResult> DeleteField(int id)
        {
            return GuardedAsync(() => _setupService.DeleteFieldAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("Setup/Fieldsets")]
        public Task<IActionResult> SaveFieldset([FromBody] InventoryFieldsetDto input)
        {
            return SavedAsync(_setupService.SaveFieldsetAsync(input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("Setup/Fieldsets/{id:int}")]
        public Task<IActionResult> DeleteFieldset(int id)
        {
            return GuardedAsync(() => _setupService.DeleteFieldsetAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("Setup/Models")]
        public Task<IActionResult> SaveModel([FromBody] InventoryModelDto input)
        {
            return SavedAsync(_setupService.SaveModelAsync(input, GetUserAndOrganization()));
        }

        [HttpDelete]
        [Route("Setup/Models/{id:int}")]
        public Task<IActionResult> DeleteModel(int id)
        {
            return GuardedAsync(() => _setupService.DeleteModelAsync(id, GetUserAndOrganization()));
        }

        [HttpPost]
        [Route("Import")]
        [ProducesResponseType(typeof(InventoryImportResultDto), StatusCodes.Status200OK)]
        public async Task<IActionResult> Import(List<IFormFile> files, [FromForm] bool updateExisting, [FromForm] bool isPreview)
        {
            if (files == null || files.Count == 0 || files.Any(file => file.Length == 0))
            {
                return BadRequest("No file uploaded");
            }

            if (files.Count > MaxImportFiles || files.Sum(file => file.Length) > MaxImportSizeInBytes)
            {
                return BadRequest("The files are too large");
            }

            var sources = new List<InventoryImportSource>();
            foreach (var file in files)
            {
                var content = new MemoryStream();
                await file.CopyToAsync(content);
                content.Position = 0;
                sources.Add(new InventoryImportSource(Path.GetFileName(file.FileName), content));
            }

            return await GuardedAsync(() => _importService.ImportAsync(sources, updateExisting, isPreview, GetUserAndOrganization()));
        }

        private Task<IActionResult> SavedAsync(Task<int> save)
        {
            return GuardedAsync(async () => new { Id = await save });
        }
    }
}
