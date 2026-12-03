using System.Collections.Generic;
using System.Linq;
using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Wall;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Moderator;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Presentation.WebViewModels.Models.Wall;
using Shrooms.Presentation.WebViewModels.Models.Wall.Moderator;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="Walls"/> AutoMapper profile.</summary>
    public class WallsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateViewModelToDtoMappings(config);
            CreateDtoToViewModelMappings(config);
            CreateEntitiesToDtoMappings(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<WallDto, WallListViewModel>();
            config.NewConfig<UserWallDto, UserWallViewModel>();
            config.NewConfig<ModeratorDto, ModeratorViewModel>();
            config.NewConfig<WallMemberDto, WallMemberViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            // AutoMapper's MapFrom swallows the NullReferenceException of a null Moderators and maps an empty list; Mapster
            // would throw, so the null check is spelled out (EmptyCollectionIfNull then turns the null into []).
            config.NewConfig<CreateWallViewModel, CreateWallDto>()
                .Map(dest => dest.ModeratorsIds, src => src.Moderators != null ? src.Moderators.Select(x => x.Id) : null)
                .Ignore(dest => dest.Access, dest => dest.MembersIds, dest => dest.Type)
                .IgnoreUserOrgDto();
            config.NewConfig<UpdateWallViewModel, UpdateWallDto>()
                .Map(dest => dest.ModeratorsIds, src => src.Moderators != null ? src.Moderators.Select(x => x.Id) : null)
                .IgnoreUserOrgDto();
        }

        private static void CreateEntitiesToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<Post, PostDto>()
                .Ignore(dest => dest.Author, dest => dest.Likes, dest => dest.IsLiked, dest => dest.IsEdited, dest => dest.CanModerate, dest => dest.IsWatched)
                .Map(dest => dest.Comments, src => new List<CommentDto>())
                .Map(dest => dest.WallType, src => src.Wall.Type)
                .Map(dest => dest.WallName, src => src.Wall.Name);

            config.NewConfig<Comment, CommentDto>()
                .Ignore(dest => dest.Author, dest => dest.Likes, dest => dest.IsLiked, dest => dest.IsEdited, dest => dest.CanModerate);

            config.NewConfig<ApplicationUser, UserDto>()
                .Map(dest => dest.UserId, src => src.Id)
                .Map(dest => dest.FullName, src => src.FullName)
                .Map(dest => dest.PictureId, src => src.PictureId);
        }
    }
}
