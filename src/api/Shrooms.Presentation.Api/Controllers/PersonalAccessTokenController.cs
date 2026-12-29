using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;
using Shrooms.Contracts.Exceptions;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.Common.Helpers;

namespace Shrooms.Presentation.Api.Controllers
{
    /// <summary>
    /// The signed-in user's own personal access tokens. Only a browser session can manage them: a token
    /// cannot list, mint or revoke tokens. Creating one needs MCP access (Organization tab).
    /// </summary>
    [Authorize]
    [DisallowPersonalAccessToken]
    [Route("PersonalAccessToken")]
    public class PersonalAccessTokenController : BaseController
    {
        private readonly IPersonalAccessTokenService _personalAccessTokenService;
        private readonly ISessionStampService _sessionStampService;

        public PersonalAccessTokenController(IPersonalAccessTokenService personalAccessTokenService, ISessionStampService sessionStampService)
        {
            _personalAccessTokenService = personalAccessTokenService;
            _sessionStampService = sessionStampService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<PersonalAccessTokenDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> List(CancellationToken cancellationToken = default)
        {
            return Ok(await _personalAccessTokenService.GetAllAsync(GetUserAndOrganization(), cancellationToken));
        }

        [HttpPost]
        [ProducesResponseType(typeof(CreatedPersonalAccessTokenDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Create([FromBody] NewPersonalAccessTokenDto input)
        {
            // A token outlives the impersonation and is logged as the user, so it would hide who acts.
            if (User.IsImpersonated())
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    ErrorCode = ErrorCodes.PersonalAccessTokenWhileImpersonating,
                    ErrorMessage = "Tokens cannot be created while impersonating a user"
                });
            }

            // A password reset ends the user's tokens but not their sessions: one that someone else holds
            // must not make a new token.
            var user = GetUserAndOrganization();
            var sessionStamp = User.GetSessionStamp();
            if (!await _sessionStampService.IsCurrentAsync(sessionStamp, user))
            {
                return SessionOutdated();
            }

            try
            {
                var created = await _personalAccessTokenService.CreateAsync(input, HttpContext.GetRequestedTenant(), user);

                // A reset since the check above has already revoked the user's tokens, without this one.
                if (!await _sessionStampService.IsCurrentAsync(sessionStamp, user))
                {
                    await _personalAccessTokenService.RevokeAsync(created.Id, user);
                    return SessionOutdated();
                }

                // The body holds the secret: keep it out of every cache.
                Response.Headers.CacheControl = "no-store";
                return Ok(created);
            }
            catch (ValidationException e) when (e.ErrorCode == ErrorCodes.McpAccessNotGranted)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { e.ErrorCode, e.ErrorMessage });
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpDelete]
        [Route("{id:int}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Revoke(int id)
        {
            try
            {
                await _personalAccessTokenService.RevokeAsync(id, GetUserAndOrganization());
                return Ok();
            }
            catch (ValidationException e) when (e.ErrorCode == ErrorCodes.PersonalAccessTokenNotFound)
            {
                return NotFound();
            }
        }

        /// <summary>401, so the web app asks for a new sign-in.</summary>
        private IActionResult SessionOutdated()
        {
            return Unauthorized(new
            {
                ErrorCode = ErrorCodes.PersonalAccessTokenSessionOutdated,
                ErrorMessage = "Sign in again to create a token"
            });
        }
    }
}
