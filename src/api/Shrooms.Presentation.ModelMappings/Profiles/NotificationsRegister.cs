using System.Collections.Generic;
using Mapster;
using Shrooms.Contracts.DataTransferObjects.Notification;
using Shrooms.Contracts.ViewModels.Notifications;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.DataLayer.EntityModels.Models.Notifications;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="Notifications"/> AutoMapper profile.</summary>
    public class NotificationsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<Notification, NotificationDto>()
                .Map(dest => dest.SourceIds, src => src.Sources);
            config.NewConfig<NotificationDto, NotificationViewModel>()
                .Map(dest => dest.StackedIds, src => new List<int>())
                .Map(dest => dest.Others, src => 0);

            config.NewConfig<WallPostViewModel, NotificationDto>()
                .Map(dest => dest.Description, src => src.MessageBody)
                .Map(dest => dest.Title, src => src.Author.FullName);

            config.NewConfig<Sources, SourcesDto>();
            config.NewConfig<SourcesDto, SourcesViewModel>();
        }
    }
}
