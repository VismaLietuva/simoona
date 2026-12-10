using Mapster;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Seats;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.PostModels;
using Shrooms.Presentation.WebViewModels.Models.User;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the office, floor, room and seat maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class OfficesRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateOfficeMappings(config);
            CreateFloorMappings(config);
            CreateRoomMappings(config);
            CreateRoomTypeMappings(config);
        }

        private static void CreateOfficeMappings(TypeAdapterConfig config)
        {
            config.NewConfig<OfficePostViewModel, Office>()
                .Ignore(dest => dest.Id, dest => dest.Floors);
            config.NewConfig<Office, OfficeViewModel>()
                .PreserveReference(true);
            config.NewConfig<Office, OfficePostViewModel>();
            config.NewConfig<Office, OfficeMiniViewModel>();
            config.NewConfig<Office, OfficeDropdownViewModel>();
        }

        private static void CreateFloorMappings(TypeAdapterConfig config)
        {
            config.NewConfig<FloorPostViewModel, Floor>()
                .Ignore(dest => dest.Id, dest => dest.Office);
            config.NewConfig<Floor, FloorViewModel>()
                .PreserveReference(true);
            config.NewConfig<Floor, FloorPostViewModel>();
            config.NewConfig<Floor, FloorMiniViewModel>();
        }

        private static void CreateRoomMappings(TypeAdapterConfig config)
        {
            config.NewConfig<RoomPostViewModel, Room>()
                .Ignore(dest => dest.Id, dest => dest.ApplicationUsers, dest => dest.Floor, dest => dest.RoomType);
            config.NewConfig<Room, RoomViewModel>()
                .PreserveReference(true)
                .Map(dest => dest.Office, src => src.Floor.Office);
            config.NewConfig<RoomViewModel, Room>()
                .PreserveReference(true);
            config.NewConfig<Room, RoomPostViewModel>();
            config.NewConfig<Room, RoomMiniViewModel>();
            config.NewConfig<Room, AbstractViewModel>();

            config.NewConfig<Seat, PermanentSeatViewModel>();
        }

        private static void CreateRoomTypeMappings(TypeAdapterConfig config)
        {
            config.NewConfig<RoomTypePostViewModel, RoomType>()
                .Ignore(dest => dest.Id, dest => dest.OrganizationId, dest => dest.Rooms);
            config.NewConfig<RoomType, RoomTypeViewModel>();
            config.NewConfig<RoomType, RoomTypePostViewModel>();
            config.NewConfig<RoomType, RoomTypeMiniViewModel>();
        }
    }
}
