using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Premium.DataTransferObjects.Models.OfficeMap;
using Shrooms.Premium.Presentation.WebViewModels.Map;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="OfficeMapProfile"/> AutoMapper profile.</summary>
    public class OfficeMapRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateOfficeMapMappings(config);
            CreateMapViewModelMappings(config);
        }

        private static void CreateOfficeMapMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationUser, OfficeUserDto>()
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title);

            config.NewConfig<Room, OfficeRoomDto>();

            config.NewConfig<Office, OfficeDto>();
        }

        private static void CreateMapViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<Room, MapRoomViewModel>();
            config.NewConfig<Floor, MapFloorViewModel>()
                .Map(dest => dest.OrganizationName, src => src.Organization.ShortName);
            config.NewConfig<Floor, MapAllFloorsViewModel>();
            config.NewConfig<Office, MapOfficeViewModel>();
            config.NewConfig<RoomType, MapRoomTypeViewModel>();
            config.NewConfig<ApplicationUser, MapApplicationUserViewModel>();
        }
    }
}
