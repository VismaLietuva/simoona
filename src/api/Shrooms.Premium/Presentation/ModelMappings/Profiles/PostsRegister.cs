using System.Collections.Generic;
using Mapster;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Premium.Presentation.WebViewModels.Events;
using Shrooms.Premium.Presentation.WebViewModels.Wall.Posts;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="PostsProfile"/> AutoMapper profile.</summary>
    public class PostsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<NewlyCreatedPostDto, EventPostViewModel>();
            config.NewConfig<PostDto, EventPostViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ShareEventViewModel, NewPostDto>()
                .Map(dest => dest.SharedEventId, src => src.Id)
                .Map(dest => dest.MentionedUserIds, src => new List<string>());
        }
    }
}
