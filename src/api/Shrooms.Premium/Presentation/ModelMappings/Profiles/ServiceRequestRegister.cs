using System;
using System.Linq;
using Mapster;
using Shrooms.Contracts.Constants;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Presentation.WebViewModels.KudosShop;
using Shrooms.Premium.Presentation.WebViewModels.ServiceRequests;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="ServiceRequestProfile"/> AutoMapper profile.</summary>
    public class ServiceRequestRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateViewModelToDtoMappings(config);
            CreateViewModelMappings(config);
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ServiceRequestCommentPostViewModel, ServiceRequestCommentDto>();
            // Not translated: the profile's Ignore(Id) and Ignore(StatusId). ServiceRequestCreateViewModel has neither, so
            // they change nothing here, but Mapster applies a base source type's config to derived ones (implicit source
            // inheritance) and an inherited Ignore cannot be overridden: it would drop Id and StatusId from
            // ServiceRequestUpdateViewModel -> ServiceRequestDto below.
            config.NewConfig<ServiceRequestCreateViewModel, ServiceRequestDto>()
                .Ignore(dest => dest.CategoryName);
            config.NewConfig<ServiceRequestUpdateViewModel, ServiceRequestDto>()
                .Ignore(dest => dest.CategoryName);

            // Service request category mappings
            config.NewConfig<ServiceRequestCategoryViewModel, ServiceRequestCategoryDto>()
                .Ignore(dest => dest.IsNecessary);
            config.NewConfig<ServiceRequestCategoryCreateViewModel, ServiceRequestCategoryDto>()
                .Ignore(dest => dest.IsNecessary, dest => dest.Id);
        }

        private static void CreateViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ServiceRequest, ServiceRequestViewModel>()
                .Map(dest => dest.KudosShopItem, src => src.KudosShopItemId.HasValue ? src.KudosShopItem : null)
                .Map(dest => dest.CoachDecision, src => src.CoachDecision.HasValue ? src.CoachDecision.Value.ToString() : null)
                .Map(dest => dest.CoachDecisionBy, src => src.CoachDecisionBy != null ? src.CoachDecisionBy.FirstName + " " + src.CoachDecisionBy.LastName : null)
                .Map(dest => dest.CoachDecisionAt, src => src.CoachDecisionAt.HasValue ? DateTime.SpecifyKind(src.CoachDecisionAt.Value, DateTimeKind.Utc) : (DateTime?)null)
                .Map(dest => dest.AwaitingCoachDecision, src => src.CategoryName == BusinessLayerConstants.AdditionalHardwareServiceCategory &&
                                                                 src.CoachDecision == null &&
                                                                 src.Employee != null && src.Employee.ManagerId != null &&
                                                                 src.Status != null && ServiceRequestConstants.PendingStatuses.Contains(src.Status.Title));
            config.NewConfig<ApplicationUser, ServiceRequestEmployeeViewModel>();
            config.NewConfig<KudosShopItem, KudosShopItemViewModel>();
            config.NewConfig<ServiceRequestPostViewModel, ServiceRequest>().TwoWays();

            config.NewConfig<ServiceRequestComment, ServiceRequestCommentViewModel>()
                .Map(dest => dest.EmployeeFirstName, src => src.Employee.FirstName)
                .Map(dest => dest.EmployeeLastName, src => src.Employee.LastName);
        }
    }
}
