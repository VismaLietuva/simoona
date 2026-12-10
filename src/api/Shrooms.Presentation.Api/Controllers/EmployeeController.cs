using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Employees;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.ViewModels;
using Shrooms.Domain.Extensions;
using Shrooms.Domain.Services.Employees;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.Employees;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Shrooms.Presentation.Api.Controllers
{
    [Route("Employees")]
    [Authorize]
    public class EmployeeController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IEmployeeListingService _employeeListingService;

        public EmployeeController(IMapper mapper, IEmployeeListingService employeeListingService)
        {
            _mapper = mapper;
            _employeeListingService = employeeListingService;
        }

        [Route("")]
        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.EmployeeList)]
        [ProducesResponseType(typeof(PagedViewModel<EmployeeViewModel>), StatusCodes.Status200OK)]
        public virtual async Task<IActionResult> GetPagedEmployees([FromQuery] EmployeeListingArgsViewModel employeeArgsViewModel, CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            try
            {
                employeeArgsViewModel ??= new EmployeeListingArgsViewModel();

                var employeeArgsDto = _mapper.Map<EmployeeListingArgsViewModel, EmployeeListingArgsDto>(employeeArgsViewModel);
                var pagedEmployeeDtos = await _employeeListingService.GetPagedEmployeesAsync(employeeArgsDto, GetUserAndOrganization(), cancellationToken);
                var employeeViewModels = _mapper.Map<IEnumerable<EmployeeDto>, IEnumerable<EmployeeViewModel>>(pagedEmployeeDtos);

                return Ok(pagedEmployeeDtos.ToPagedViewModel(employeeViewModels, employeeArgsViewModel));
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }
    }
}
