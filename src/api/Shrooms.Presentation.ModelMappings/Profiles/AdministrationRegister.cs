using Mapster;
using Shrooms.Contracts.DataTransferObjects.Models.Administration;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the administration maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class AdministrationRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            // HasRoom is what AdministrationUserRoomResolver computes for AutoMapper.
            config.NewConfig<ApplicationUser, AdministrationUserDto>()
                .Map(dest => dest.HasRoom, src => src.RoomId != null && !(src.RoomId <= 0))
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title);

            config.NewConfig<Project, AdministrationProjectDto>();
            config.NewConfig<Skill, AdministrationSkillDto>();
        }
    }
}
