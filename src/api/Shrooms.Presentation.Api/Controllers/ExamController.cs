using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MapsterMapper;
using MoreLinq;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.Exam;
using X.PagedList;
using Microsoft.EntityFrameworkCore;
using X.PagedList.EF;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [ApiController]
    [Route("[controller]/[action]")]
    public class ExamController : ControllerBase
    {
        private readonly IMapper _mapper;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IRepository<Exam> _examRepository;

        public ExamController(IMapper mapper, IUnitOfWork unitOfWork)
        {
            _mapper = mapper;
            _unitOfWork = unitOfWork;
            _examRepository = unitOfWork.GetRepository<Exam>();
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Exam)]
        public async Task<ExamViewModel> Get(int id, string includeProperties = "")
        {
            var examModel = await _examRepository.Get(e => e.Id == id, includeProperties: includeProperties).FirstOrDefaultAsync();
            var examViewModel = _mapper.Map<Exam, ExamViewModel>(examModel);
            return examViewModel;
        }

        [HttpPost]
        [ValidationFilter]
        [PermissionAuthorize(Permission = BasicPermissions.Exam)]
        public async Task<IActionResult> Post(IList<ExamPostViewModel> models)
        {
            foreach (var model in models)
            {
                var exam = await _examRepository.Get(e => model.Number == e.Number && model.Title == e.Title).FirstOrDefaultAsync();
                if (exam == null)
                {
                    exam = _mapper.Map<Exam>(model);
                    _examRepository.Insert(exam);
                    await _unitOfWork.SaveAsync();
                }

                model.Id = exam.Id;
            }

            return StatusCode(201, models);
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Exam)]
        public async Task<IEnumerable<ExamAutoCompleteViewModel>> GetExamForAutoComplete(string s, int pageSize = WebApiConstants.DefaultAutocompleteListSize)
        {
            var start = s.ToLower();
            var matches = await _examRepository.Get(e => e.Title.Contains(start))
                   .OrderBy(e => e.Title)
                   .ToListAsync();
            var exams = matches.DistinctBy(d => d.Title).Take(pageSize).ToList();

            return _mapper.Map<IEnumerable<ExamAutoCompleteViewModel>>(exams);
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Exam)]
        public async Task<IEnumerable<ExamAutoCompleteViewModel>> GetExamNumbersForAutoComplete(string title, string s, int pageSize = WebApiConstants.DefaultAutocompleteListSize)
        {
            var start = s.ToLower();
            var matches = await _examRepository.Get(e => e.Title == title && e.Number.ToLower().Contains(start))
                  .OrderBy(e => e.Number)
                  .ToListAsync();
            var exams = matches.DistinctBy(e => e.Number).Take(pageSize).ToList();

            return _mapper.Map<IEnumerable<ExamAutoCompleteViewModel>>(exams);
        }

        [HttpGet]
        [PermissionAuthorize(Permission = BasicPermissions.Exam)]
        public async Task<IEnumerable<ExamAutoCompleteViewModel>> GetExamForAutoCompleteByTitleAndNumber(string title, string number, int pageSize = WebApiConstants.DefaultAutocompleteListSize)
        {
            number ??= string.Empty;
            title ??= string.Empty;

            var matches = await _examRepository.Get(e => e.Title.Contains(title) && e.Number.Contains(number))
                  .OrderBy(e => e.Number)
                  .ToListAsync();
            var exams = matches.DistinctBy(e => e.Number).Take(pageSize).ToList();

            return _mapper.Map<IEnumerable<ExamAutoCompleteViewModel>>(exams);
        }
    }
}
