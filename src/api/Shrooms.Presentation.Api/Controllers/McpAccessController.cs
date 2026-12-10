using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Models.McpAccess;
using Shrooms.Contracts.Exceptions;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Presentation.Api.Controllers
{
    /// <summary>
    /// Who may use the MCP server (AI assistants), managed in the administration Organization tab.
    /// Browser sessions only: a personal access token must not be able to hand out MCP access.
    /// </summary>
    [Authorize]
    [DisallowPersonalAccessToken]
    [Route("McpAccess")]
    public class McpAccessController : BaseController
    {
        private readonly IMcpAccessService _mcpAccessService;

        public McpAccessController(IMcpAccessService mcpAccessService)
        {
            _mcpAccessService = mcpAccessService;
        }

        [HttpGet]
        [Route("Users")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Organization)]
        [ProducesResponseType(typeof(IEnumerable<McpAccessUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Users(CancellationToken cancellationToken = default)
        {
            return Ok(await _mcpAccessService.GetUsersAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpPut]
        [Route("Users/{userId}")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Organization)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Grant(string userId)
        {
            try
            {
                await _mcpAccessService.GrantAsync(userId, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e) when (e.ErrorCode == ErrorCodes.UserNotFound)
            {
                return NotFound();
            }
        }

        [HttpDelete]
        [Route("Users/{userId}")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Organization)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Remove(string userId)
        {
            await _mcpAccessService.RemoveAsync(userId, GetUserAndOrganization());
            return Ok();
        }

        [HttpGet]
        [Route("Me")]
        [ProducesResponseType(typeof(McpAccessStatusDto), StatusCodes.Status200OK)]
        public async Task<IActionResult> Me(CancellationToken cancellationToken = default)
        {
            return Ok(new McpAccessStatusDto { HasAccess = await _mcpAccessService.HasAccessAsync(GetUserAndOrganization(), cancellationToken) });
        }
    }
}
