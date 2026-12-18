using System.Collections.Generic;
using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Posts;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.Presentation.WebViewModels.Models.Wall.Posts;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="Posts"/> AutoMapper profile.</summary>
    public class PostsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<NewlyCreatedPostDto, WallPostViewModel>();
            config.NewConfig<NewPostDto, WallPostViewModel>();
            config.NewConfig<PostDto, WallPostViewModel>();
            config.NewConfig<SharedEventSummaryDto, SharedEventSummaryViewModel>();
            config.NewConfig<SharedEventAttendeeDto, SharedEventAttendeeViewModel>();
            config.NewConfig<SharedVideoSummaryDto, SharedVideoSummaryViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CreateWallPostViewModel, NewPostDto>()
                .Map(dest => dest.Images, src => src.PictureId != null ? new List<string> { src.PictureId } : src.Images);

            config.NewConfig<EditPostViewModel, EditPostDto>()
                .Map(dest => dest.Images, src => src.PictureId != null ? new List<string> { src.PictureId } : src.Images);
        }
    }
}
