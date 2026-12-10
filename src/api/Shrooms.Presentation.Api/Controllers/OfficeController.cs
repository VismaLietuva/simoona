using MapsterMapper;
using MoreLinq;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.FilterPresets;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.PostModels;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using X.PagedList;
using X.PagedList.Extensions;
using Microsoft.EntityFrameworkCore;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    public class OfficeController : AbstractWebApiController<Office, OfficeViewModel, OfficePostViewModel>
    {
        private readonly IFilterPresetService _filterPresetService;

        public OfficeController(IMapper mapper, IUnitOfWork unitOfWork, IFilterPresetService filterPresetService)
            : base(mapper, unitOfWork)
        {
            _filterPresetService = filterPresetService;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Office)]
        public override async Task<IEnumerable<OfficeViewModel>> GetAll(int maxResults = 0, string orderBy = null, string includeProperties = null)
        {
            return await base.GetAll(maxResults, orderBy, includeProperties);
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Office)]
        public async Task<OfficeViewModel> GetDefault()
        {
            var office = _mapper.Map<Office, OfficeViewModel>(await _repository.Get(o => o.IsDefault).FirstOrDefaultAsync());

            if (office == null)
            {
                office = _mapper.Map<Office, OfficeViewModel>(await _repository.Get().FirstOrDefaultAsync());
            }

            return office ?? new OfficeViewModel();
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Office)]
        public async Task<IEnumerable<OfficeDropdownViewModel>> GetAllOfficesForDropdown()
        {
            var offices = await _repository.Get().ToListAsync();
            var defaultOffice = offices.FirstOrDefault(x => x.Name == "Vilniaus ofisas" && x.OrganizationId == 2);
            if (defaultOffice != null)
            {
                offices.Remove(defaultOffice);
                offices.Insert(index: 0, defaultOffice);
            }

            var mappedOffices = _mapper.Map<IEnumerable<OfficeDropdownViewModel>>(offices);

            return mappedOffices;
        }

        [HttpGet]
        [PermissionAuthorize(Permission = AdministrationPermissions.Office)]
        public override async Task<PagedViewModel<OfficeViewModel>> GetPaged(string includeProperties = null,
            int page = 1,
            int pageSize = WebApiConstants.DefaultPageSize,
            string sort = null,
            string dir = "",
            string s = "")
        {
            if (sort == "City" || sort == "Country" || sort == "Street" || sort == "Building")
            {
                sort = "Address." + sort;
            }

            if (sort == "StreetBuilding")
            {
                sort = "Address.Street";
            }

            var sortString = string.IsNullOrEmpty(sort) ? null : $"{sort} {dir}";

            IQueryable<Office> offices;
            if (string.IsNullOrEmpty(s))
            {
                offices = _repository.Get(orderBy: sortString, includeProperties: includeProperties);
            }
            else
            {
                offices = _repository.Get(o => o.Address.City.Contains(s) || o.Address.Country.Contains(s)
                                                    || o.Address.Street.Contains(s) || o.Address.Building.Contains(s)
                                                    || o.Name.Contains(s),
                                                  orderBy: sortString, includeProperties: includeProperties);
            }

            var officesViewModel = _mapper.Map<IEnumerable<Office>, IEnumerable<OfficeViewModel>>(await offices.ToListAsync());

            var officeViewModels = officesViewModel as IList<OfficeViewModel> ?? officesViewModel.ToList();
            officeViewModels.ForEach(o => o.Floors.ForEach(f =>
            {
                o.RoomsCount += f.RoomsCount;
                f.Rooms.ForEach(r =>
                {
                    o.ApplicationUsersCount += r.ApplicationUsersCount;
                });
            }));

            var pagedList = officeViewModels.ToPagedList(page, pageSize);

            var pagedModel = new PagedViewModel<OfficeViewModel>
            {
                PagedList = pagedList,
                PageCount = pagedList.PageCount,
                ItemCount = pagedList.TotalItemCount,
                PageSize = pageSize
            };

            return pagedModel;
        }

        [HttpPost]
        [PermissionAuthorize(Permission = AdministrationPermissions.Office)]
        public override async Task<IActionResult> Post([FromBody] OfficePostViewModel model)
        {
            if (model == null)
            {
                return BadRequest();
            }

            var office = _mapper.Map<OfficePostViewModel, Office>(model);

            if (office.IsDefault)
            {
                await ResetDefaultOfficeAsync();
            }

            _repository.Insert(office);
            await _unitOfWork.SaveAsync();

            return StatusCode(201);
        }

        [HttpPut]
        [PermissionAuthorize(Permission = AdministrationPermissions.Office)]
        public override async Task<IActionResult> Put([FromBody] OfficePostViewModel viewModel)
        {
            if (viewModel == null)
            {
                return BadRequest();
            }

            var model = await _repository.GetByIdAsync(viewModel.Id);
            _mapper.Map(viewModel, model);

            if (model.IsDefault)
            {
                await ResetDefaultOfficeAsync();
                model.IsDefault = true;
            }

            _repository.Update(model);
            await _unitOfWork.SaveAsync();

            return StatusCode(201);
        }

        [HttpDelete("{id}")]
        [PermissionAuthorize(Permission = AdministrationPermissions.Office)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public override async Task<IActionResult> Delete(int id)
        {
            var office = await _repository.Get(o => o.Id == id, includeProperties: "Floors,Floors.Rooms,Floors.Rooms.ApplicationUsers").FirstOrDefaultAsync();

            if (office == null)
            {
                return NotFound();
            }

            office.Floors.ForEach(f =>
            {
                f.Rooms?.ForEach(r =>
                {
                    r.ApplicationUsers?.ForEach(e => e.RoomId = null);
                    r.FloorId = null;
                });
                f.OfficeId = null;
            });

            var officeId = office.Id;

            _repository.Delete(office);

            await _unitOfWork.SaveAsync();

            await _filterPresetService.RemoveDeletedTypeFromPresetsAsync(
                officeId.ToString(),
                FilterType.Offices,
                GetOrganizationId());

            return Ok();
        }

        private async Task ResetDefaultOfficeAsync()
        {
            await _repository.Get(o => o.IsDefault).ForEachAsync(o => o.IsDefault = false);
        }
    }
}
