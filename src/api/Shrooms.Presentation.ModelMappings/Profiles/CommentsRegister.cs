using System.Collections.Generic;
using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Wall.Comments;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Presentation.WebViewModels.Models.PostModels;
using Shrooms.Presentation.WebViewModels.Models.Wall.Posts.Comments;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="Comments"/> AutoMapper profile.</summary>
    public class CommentsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
            CreateEntityToViewModel(config);
            CreateViewModelToEntity(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CommentDto, CommentViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<EditCommentViewModel, EditCommentDto>()
                .IgnoreUserOrgDto()
                .Map(dest => dest.Images, src => src.PictureId != null ? new List<string> { src.PictureId } : src.Images);
            config.NewConfig<NewCommentViewModel, NewCommentDto>()
                .IgnoreUserOrgDto()
                .Map(dest => dest.Images, src => src.PictureId != null ? new List<string> { src.PictureId } : src.Images);
            config.NewConfig<CommentPostViewModel, EditCommentDto>()
                .IgnoreUserOrgDto();
            config.NewConfig<CommentPostViewModel, NewCommentDto>()
                .IgnoreUserOrgDto();
        }

        private static void CreateEntityToViewModel(TypeAdapterConfig config)
        {
            config.NewConfig<Comment, Presentation.WebViewModels.Models.CommentViewModel>();
            config.NewConfig<Comment, CommentPostViewModel>();
        }

        private static void CreateViewModelToEntity(TypeAdapterConfig config)
        {
            config.NewConfig<Presentation.WebViewModels.Models.CommentViewModel, Comment>();
            config.NewConfig<CommentPostViewModel, Comment>();
        }
    }
}
