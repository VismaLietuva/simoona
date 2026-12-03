using Mapster;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>
    /// Maps from the <see cref="Other"/> AutoMapper profile translated ahead of PR 5, because a translated map elsewhere
    /// maps through them. PR 5 moves them into the feature registers it splits <see cref="Other"/> into.
    /// </summary>
    public class OtherRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            // CommitteePostDto -> Committee maps Leads and Delegates through this one. Without the Ignore, Mapster maps the
            // JobPosition string onto the JobPosition entity and throws InvalidCastException.
            config.NewConfig<ApplicationUserMinimalDto, ApplicationUser>()
                .Ignore(dest => dest.JobPosition);
        }
    }
}
