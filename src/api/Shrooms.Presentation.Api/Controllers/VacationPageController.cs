using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.VacationPages;
using Shrooms.Domain.Services.VacationPages;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.VacationPage;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [Route("VacationPage")]
    public class VacationPageController : BaseController
    {
        private readonly IVacationPageService _vacationPageService;
        private readonly IMapper _mapper;

        public VacationPageController(IVacationPageService vacationPageService, IMapper mapper)
        {
            _vacationPageService = vacationPageService;
            _mapper = mapper;
        }

        [HttpGet]
        [Route("Get")]
        [ProducesResponseType(typeof(VacationPageViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetVacationPage()
        {
            var vacationPageDto = await _vacationPageService.GetVacationPage(GetOrganizationId());

            if (vacationPageDto == null)
            {
                return NotFound();
            }

            return Ok(_mapper.Map<VacationPageDto, VacationPageViewModel>(vacationPageDto));
        }

        [HttpPut]
        [Route("Edit")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Vacation)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> EditVacationPage(VacationPageViewModel vacationPageViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            var userAndOrg = GetUserAndOrganization();
            var vacationPageDto = _mapper.Map<VacationPageViewModel, VacationPageDto>(vacationPageViewModel);

            await _vacationPageService.EditVacationPage(userAndOrg, vacationPageDto);

            return Ok();
        }
    }
}
