using System.Collections.Generic;
using AutoMapper;
using Shrooms.Contracts.DataTransferObjects.Models.VideoLibrary;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Presentation.WebViewModels.Models.VideoLibrary;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    public class VideoLibrary : Profile
    {
        public VideoLibrary()
        {
            CreateDtoToViewModelMappings();
            CreateViewModelToDtoMappings();
        }

        private void CreateDtoToViewModelMappings()
        {
            CreateMap<VideoTypeDto, VideoTypeViewModel>(MemberList.None);
            CreateMap<VideoLibraryItemDto, VideoLibraryItemViewModel>(MemberList.None);
            CreateMap<VideoLibraryMaterialDto, VideoLibraryMaterialViewModel>(MemberList.None);
            CreateMap<VideoLibraryFiltersDto, VideoLibraryFiltersViewModel>(MemberList.None);
        }

        private void CreateViewModelToDtoMappings()
        {
            CreateMap<VideoTypeViewModel, VideoTypeDto>(MemberList.None);
            CreateMap<NewVideoTypeViewModel, VideoTypeDto>(MemberList.None);
            CreateMap<VideoLibraryItemViewModel, VideoLibraryItemDto>(MemberList.None)
                .ForMember(dest => dest.Materials, opt => opt.AllowNull());
            CreateMap<NewVideoLibraryItemViewModel, VideoLibraryItemDto>(MemberList.None);
            CreateMap<VideoLibraryMaterialViewModel, VideoLibraryMaterialDto>(MemberList.None);
            CreateMap<VideoLibraryListArgsViewModel, VideoLibraryListArgsDto>(MemberList.None);
            CreateMap<VideoLibraryFiltersArgsViewModel, VideoLibraryFiltersArgsDto>(MemberList.None);
            CreateMap<ShareVideoViewModel, NewPostDto>(MemberList.None)
                .ForMember(dest => dest.SharedVideoId, opt => opt.MapFrom(u => u.Id))
                .ForMember(dest => dest.MentionedUserIds, opt => opt.MapFrom(_ => new List<string>()));
        }
    }
}
