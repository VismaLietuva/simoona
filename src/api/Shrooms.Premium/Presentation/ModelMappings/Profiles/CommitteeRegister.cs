using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Committee;
using Shrooms.Premium.DataTransferObjects.Models.Committees;
using Shrooms.Premium.Presentation.WebViewModels.Committees;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="CommitteeProfile"/> AutoMapper profile.</summary>
    public class CommitteeRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateViewModelToDtoMappings(config);
            CreateViewModelMappings(config);
            CreateDtoMappings(config);
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CommitteePostViewModel, CommitteePostDto>();
            config.NewConfig<CommitteeSuggestionPostViewModel, CommitteeSuggestionPostDto>();
        }

        private static void CreateViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CommitteeViewModel, Committee>().TwoWays();
            config.NewConfig<CommitteePostViewModel, Committee>().TwoWays();

            config.NewConfig<CommitteeSuggestionDto, CommitteeSuggestionViewModel>();
        }

        private static void CreateDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CommitteePostDto, Committee>()
                .Ignore(dest => dest.Members);
            config.NewConfig<CommitteeSuggestionPostDto, CommitteeSuggestion>();

            config.NewConfig<Committee, CommitteeViewDto>();
            config.NewConfig<ApplicationUser, CommitteeMembersDto>();
            config.NewConfig<CommitteeSuggestion, CommitteeSuggestionDto>();
        }
    }
}
