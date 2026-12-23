using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.Employees;
using Shrooms.Presentation.WebViewModels.Models.PostModels;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>The organization, address and working hours maps.</summary>
    public class OrganizationsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            config.NewConfig<OrganizationViewModel, Organization>().TwoWays();
            config.NewConfig<OrganizationPostViewModel, Organization>().TwoWays();

            config.NewConfig<AddressViewModel, Address>().TwoWays();
            config.NewConfig<AddressPostViewModel, Address>().TwoWays();

            config.NewConfig<WorkingHours, WorkingHoursViewModel>().TwoWays();
            config.NewConfig<WorkingHours, WorkingHourslWithOutLunchViewModel>();
        }
    }
}
