using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Presentation.WebViewModels.Models.Users.Kudos;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the kudos and welcome kudos maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class UserKudosRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<KudosType, KudosTypeDto>();
            config.NewConfig<KudosType, KudosTypeViewModel>();
            config.NewConfig<KudosTypeDto, KudosTypeViewModel>();

            config.NewConfig<KudosLog, UserKudosInformationDto>();
            config.NewConfig<KudosLog, UserKudosInformationViewModel>();
            config.NewConfig<UserKudosInformationDto, UserKudosInformationViewModel>();

            config.NewConfig<ApplicationUser, UserKudosViewModel>();
            config.NewConfig<UserKudosDto, UserKudosViewModel>();
            config.NewConfig<KudosPieChartSliceDto, KudosPieChartSliceViewModel>();
            config.NewConfig<KudosLogInputModel, KudosLogInputDto>();

            config.NewConfig<WelcomeKudosDto, WelcomeKudosViewModel>();
            config.NewConfig<WelcomeKudosViewModel, WelcomeKudosDto>();
        }
    }
}
