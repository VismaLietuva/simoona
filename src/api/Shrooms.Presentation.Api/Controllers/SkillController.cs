using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.Skill;
using X.PagedList;
using Microsoft.EntityFrameworkCore;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [ApiController]
    [Route("Skill")]
    public class SkillController : ControllerBase
    {
        private readonly IMapper _mapper;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IRepository<Skill> _skillRepository;

        public SkillController(IMapper mapper, IUnitOfWork unitOfWork)
        {
            _mapper = mapper;
            _unitOfWork = unitOfWork;
            _skillRepository = unitOfWork.GetRepository<Skill>();
        }

        [HttpPost("Post")]
        [ValidationFilter]
        [PermissionAuthorize(Permission = BasicPermissions.Skill)]
        public async Task<IActionResult> Post(SkillPostViewModel model)
        {
            var skill = await _skillRepository.Get(s => s.Title == model.Title).FirstOrDefaultAsync();
            if (skill == null)
            {
                skill = _mapper.Map<Skill>(model);
                _skillRepository.Insert(skill);
                await _unitOfWork.SaveAsync();
            }

            return StatusCode(201, _mapper.Map<SkillMiniViewModel>(skill));
        }

        [HttpGet("GetForAutoComplete")]
        [PermissionAuthorize(Permission = BasicPermissions.Skill)]
        public async Task<IEnumerable<SkillAutoCompleteViewModel>> GetForAutoComplete(string s, int pageSize = WebApiConstants.DefaultAutocompleteListSize)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return new List<SkillAutoCompleteViewModel>();
            }

            s = s.ToLowerInvariant();
            var skills = await _skillRepository.Get(sk => sk.ShowInAutoComplete && sk.Title.ToLower().StartsWith(s))
                            .OrderBy(sk => sk.Title)
                            .ToPagedListAsync(1, pageSize);

            return _mapper.Map<IEnumerable<SkillAutoCompleteViewModel>>(skills);
        }
    }
}
