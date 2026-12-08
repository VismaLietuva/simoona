using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.Roles;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the application role maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class ApplicationRolesRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationRole, RoleViewModel>();
            config.NewConfig<RoleViewModel, ApplicationRole>()
                .Ignore(dest => dest.Permissions);

            config.NewConfig<ApplicationRole, ApplicationRoleMiniViewModel>();

            config.NewConfig<ApplicationRole, ApplicationRoleViewModel>();
            config.NewConfig<ApplicationRoleViewModel, ApplicationRole>()
                .Ignore(dest => dest.OrganizationId);

            config.NewConfig<ApplicationRole, RoleMiniViewModel>()
                .Ignore(dest => dest.Permissions);
            config.NewConfig<RoleMiniViewModel, ApplicationRole>()
                .Ignore(dest => dest.Permissions, dest => dest.OrganizationId);
        }
    }
}
