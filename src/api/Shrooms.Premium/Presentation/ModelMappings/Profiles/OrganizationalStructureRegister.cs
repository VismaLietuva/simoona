using Mapster;
using Shrooms.Premium.DataTransferObjects.Models.OrganizationalStructure;
using Shrooms.Premium.Presentation.WebViewModels.OrganizationalStructure;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>The organizational structure maps.</summary>
    public class OrganizationalStructureRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            // Children holds the same type, so the map tracks references.
            config.NewConfig<OrganizationalStructureDto, OrganizationalStructureViewModel>()
                .PreserveReference(true);
        }
    }
}
