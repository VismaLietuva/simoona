using System;
using System.Linq;
using AutoMapper;
using Shrooms.Contracts.Constants;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Presentation.WebViewModels.KudosShop;
using Shrooms.Premium.Presentation.WebViewModels.ServiceRequests;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    public class ServiceRequestProfile : Profile
    {
        public ServiceRequestProfile()
        {
            CreateViewModelToDtoMappings();
            CreateViewModelMappings();
        }

        private void CreateViewModelToDtoMappings()
        {
            CreateMap<ServiceRequestCommentPostViewModel, ServiceRequestCommentDto>(MemberList.None);
            CreateMap<ServiceRequestCreateViewModel, ServiceRequestDto>(MemberList.None)
                .Ignore(x => x.Id)
                .Ignore(x => x.StatusId)
                .Ignore(x => x.CategoryName);
            CreateMap<ServiceRequestUpdateViewModel, ServiceRequestDto>(MemberList.None)
                .Ignore(x => x.CategoryName);

            //Service request category mappings
            CreateMap<ServiceRequestCategoryViewModel, ServiceRequestCategoryDto>(MemberList.None)
                .Ignore(x => x.IsNecessary);
            CreateMap<ServiceRequestCategoryCreateViewModel, ServiceRequestCategoryDto>(MemberList.None)
                .Ignore(x => x.IsNecessary)
                .Ignore(x => x.Id);
        }

        private void CreateViewModelMappings()
        {
            CreateMap<ServiceRequest, ServiceRequestViewModel>(MemberList.None)
                .ForMember(dest => dest.KudosShopItem,
                    opt => opt.MapFrom(src => src.KudosShopItemId.HasValue ? src.KudosShopItem : null))
                .ForMember(dest => dest.CoachDecisionBy,
                    opt => opt.MapFrom(src => src.CoachDecisionBy != null ? src.CoachDecisionBy.FirstName + " " + src.CoachDecisionBy.LastName : null))
                .ForMember(dest => dest.CoachDecisionAt,
                    opt => opt.MapFrom(src => src.CoachDecisionAt.HasValue ? DateTime.SpecifyKind(src.CoachDecisionAt.Value, DateTimeKind.Utc) : (DateTime?)null))
                .ForMember(dest => dest.AwaitingCoachDecision,
                    opt => opt.MapFrom(src => src.CategoryName == BusinessLayerConstants.AdditionalHardwareServiceCategory &&
                                              src.CoachDecision == null &&
                                              src.Employee != null && src.Employee.ManagerId != null &&
                                              src.Status != null && ServiceRequestConstants.PendingStatuses.Contains(src.Status.Title)));
            CreateMap<ApplicationUser, ServiceRequestEmployeeViewModel>(MemberList.None);
            CreateMap<KudosShopItem, KudosShopItemViewModel>(MemberList.None);
            CreateMap<ServiceRequestPostViewModel, ServiceRequest>(MemberList.None).ReverseMap();

            CreateMap<ServiceRequestComment, ServiceRequestCommentViewModel>(MemberList.None)
               .ForMember(dest => dest.EmployeeFirstName, opt => opt.MapFrom(src => src.Employee.FirstName))
               .ForMember(dest => dest.EmployeeLastName, opt => opt.MapFrom(src => src.Employee.LastName));
        }
    }
}
