using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Models.VideoLibrary;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Extensions;
using Shrooms.Domain.Services.VideoLibrary;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Presentation.Api.BackgroundWorkers;
using Shrooms.Presentation.Api.Filters;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;
using Shrooms.Presentation.WebViewModels.Models.VideoLibrary;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Shrooms.Presentation.Api.Controllers
{
    [Authorize]
    [Route("VideoLibrary")]
    public class VideoLibraryController : BaseController
    {
        private readonly IMapper _mapper;
        private readonly IVideoLibraryService _videoLibraryService;
        private readonly IPostService _postService;
        private readonly IAsyncRunner _asyncRunner;

        public VideoLibraryController(IMapper mapper, IVideoLibraryService videoLibraryService, IPostService postService, IAsyncRunner asyncRunner)
        {
            _mapper = mapper;
            _videoLibraryService = videoLibraryService;
            _postService = postService;
            _asyncRunner = asyncRunner;
        }

        [HttpGet]
        [Route("List")]
        [PermissionAnyOfAuthorize(BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary)]
        [ProducesResponseType(typeof(PagedViewModel<VideoLibraryItemViewModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> List([FromQuery] VideoLibraryListArgsViewModel argsViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            argsViewModel ??= new VideoLibraryListArgsViewModel();

            var argsDto = _mapper.Map<VideoLibraryListArgsViewModel, VideoLibraryListArgsDto>(argsViewModel);
            SetOrganizationAndUser(argsDto);

            var pagedVideoDtos = await _videoLibraryService.GetVideosAsync(argsDto);
            var viewModels = _mapper.Map<IEnumerable<VideoLibraryItemDto>, IEnumerable<VideoLibraryItemViewModel>>(pagedVideoDtos);

            return Ok(pagedVideoDtos.ToPagedViewModel(viewModels, argsViewModel));
        }

        [HttpGet]
        [Route("Filters")]
        [PermissionAnyOfAuthorize(BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary)]
        [ProducesResponseType(typeof(VideoLibraryFiltersViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> Filters([FromQuery] VideoLibraryFiltersArgsViewModel argsViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            argsViewModel ??= new VideoLibraryFiltersArgsViewModel();

            var argsDto = _mapper.Map<VideoLibraryFiltersArgsViewModel, VideoLibraryFiltersArgsDto>(argsViewModel);
            SetOrganizationAndUser(argsDto);

            var filtersDto = await _videoLibraryService.GetFiltersAsync(argsDto);
            var viewModel = _mapper.Map<VideoLibraryFiltersDto, VideoLibraryFiltersViewModel>(filtersDto);

            return Ok(viewModel);
        }

        [HttpPost]
        [Route("Create")]
        [PermissionAnyOfAuthorize(BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Create(NewVideoLibraryItemViewModel videoViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var videoDto = _mapper.Map<NewVideoLibraryItemViewModel, VideoLibraryItemDto>(videoViewModel);
            SetOrganizationAndUser(videoDto);

            try
            {
                await _videoLibraryService.CreateVideoAsync(videoDto);
                return Ok();
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpPut]
        [Route("Update")]
        [PermissionAnyOfAuthorize(BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Update(VideoLibraryItemViewModel videoViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var videoDto = _mapper.Map<VideoLibraryItemViewModel, VideoLibraryItemDto>(videoViewModel);
            SetOrganizationAndUser(videoDto);

            try
            {
                await _videoLibraryService.UpdateVideoAsync(videoDto);
                return Ok();
            }
            catch (UnauthorizedException)
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        // Posts the video to a wall as an ordinary post that carries it, so wall followers are
        // notified the same way as for any new post.
        [HttpPost]
        [Route("Share")]
        [PermissionAuthorize(Permission = BasicPermissions.Post, AnyOf = new[] { BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary })]
        [ProducesResponseType(typeof(WallPostViewModel), StatusCodes.Status200OK)]
        public async Task<IActionResult> Share(ShareVideoViewModel shareVideoViewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var postDto = _mapper.Map<ShareVideoViewModel, NewPostDto>(shareVideoViewModel);
            SetOrganizationAndUser(postDto);
            var userHubDto = GetUserAndOrganizationHub();

            try
            {
                await _videoLibraryService.CheckIfVideoExistsAsync(shareVideoViewModel.Id, postDto.OrganizationId);

                var createdPost = await _postService.CreateNewPostAsync(postDto);

                _asyncRunner.Run<PostNotifier>(async notifier => await notifier.NotifyAboutNewPostAsync(createdPost, userHubDto), GetOrganizationName());

                return Ok(_mapper.Map<WallPostViewModel>(createdPost));
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }

        [HttpDelete]
        [Route("Delete")]
        [PermissionAnyOfAuthorize(BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<IActionResult> Delete(int id)
        {
            if (id < 1)
            {
                return BadRequest();
            }

            try
            {
                await _videoLibraryService.RemoveVideoAsync(id, GetUserAndOrganization());
                return Ok();
            }
            catch (UnauthorizedException)
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (ValidationException e)
            {
                return BadRequestWithError(e);
            }
        }
    }
}
