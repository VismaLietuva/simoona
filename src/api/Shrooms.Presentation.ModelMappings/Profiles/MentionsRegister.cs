using Mapster;
using Shrooms.Contracts.DataTransferObjects.Wall.Mentions;
using Shrooms.Presentation.WebViewModels.Models.Wall.Mentions;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>The mention maps.</summary>
    public class MentionsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<MentionPersonDto, MentionPersonViewModel>();
            config.NewConfig<MentionGroupDto, MentionGroupViewModel>();
            config.NewConfig<MentionSuggestionsDto, MentionSuggestionsViewModel>();
        }
    }
}
