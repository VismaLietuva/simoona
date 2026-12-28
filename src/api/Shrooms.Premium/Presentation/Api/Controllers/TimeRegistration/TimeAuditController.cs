using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.Domain.Services.TimeRegistration;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Premium.Presentation.Api.Controllers.TimeRegistration
{
    [Authorize]
    [Route("TimeRegistration/Accounting/Audit")]
    [PermissionAuthorize(Permission = AdministrationPermissions.TimeRegistration)]
    public class TimeAuditController : TimeRegistrationControllerBase
    {
        private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        private readonly ITimeAuditService _auditService;

        public TimeAuditController(ITimeAuditService auditService)
        {
            _auditService = auditService;
        }

        [HttpGet]
        [Route("Users")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public Task<IActionResult> Users(CancellationToken cancellationToken = default)
        {
            return ExcelAsync(_auditService.ExportUsersAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpGet]
        [Route("Approvers")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public Task<IActionResult> Approvers(CancellationToken cancellationToken = default)
        {
            return ExcelAsync(_auditService.ExportApproversAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpGet]
        [Route("Leavers")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public Task<IActionResult> Leavers(CancellationToken cancellationToken = default)
        {
            return ExcelAsync(_auditService.ExportLeaversAsync(GetUserAndOrganization(), cancellationToken));
        }

        private async Task<IActionResult> ExcelAsync(Task<FileExportDto> export)
        {
            var file = await export;
            return File(file.Content, ExcelContentType, file.FileName);
        }
    }
}
