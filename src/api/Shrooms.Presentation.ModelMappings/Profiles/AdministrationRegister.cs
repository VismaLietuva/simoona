using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Administration;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>The administration maps.</summary>
    public class AdministrationRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            // A RoomId of 0 or less counts as no room.
            config.NewConfig<ApplicationUser, AdministrationUserDto>()
                .Map(dest => dest.HasRoom, src => src.RoomId != null && !(src.RoomId <= 0))
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title);

            config.NewConfig<Project, AdministrationProjectDto>();
            config.NewConfig<Skill, AdministrationSkillDto>();
        }
    }
}
