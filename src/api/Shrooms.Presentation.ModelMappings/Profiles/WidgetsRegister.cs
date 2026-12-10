using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Banners;
using Shrooms.Contracts.DataTransferObjects.Models.Events;
using Shrooms.Contracts.DataTransferObjects.Models.Support;
using Shrooms.Presentation.WebViewModels.Models.Banners;
using Shrooms.Presentation.WebViewModels.Models.Events;
using Shrooms.Presentation.WebViewModels.Models.Support;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the widget and support maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class WidgetsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<UpcomingEventWidgetDto, UpcomingEventWidgetViewModel>();
            config.NewConfig<BannerWidgetDto, BannerWidgetViewModel>();

            config.NewConfig<SupportPostViewModel, SupportDto>();
        }
    }
}
