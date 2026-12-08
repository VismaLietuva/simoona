using Mapster;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models;
using Shrooms.Contracts.ViewModels;
using Shrooms.Contracts.ViewModels.User;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.ChangeProfile;
using Shrooms.Presentation.WebViewModels.Models.User;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the application user maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class ApplicationUsersRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateEntityToViewModelMappings(config);
            CreateViewModelToEntityMappings(config);
            CreateMinimalMappings(config);
            CreateIdMappings(config);
        }

        private static void CreateEntityToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationUser, ApplicationUserDto>();

            config.NewConfig<ApplicationUser, ApplicationUserViewModel>()
                .PreserveReference(true)
                .Ignore(dest => dest.Roles)
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title);

            config.NewConfig<ApplicationUser, ApplicationUserDetailsViewModel>()
                .Ignore(dest => dest.Roles)
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title)
                .Map(dest => dest.Projects, src => src.Projects)
                .Map(dest => dest.DailyMailingHour, src => src.Settings.DailyMailingHour);

            config.NewConfig<ApplicationUser, ChangeProfileInfoViewModel>()
                .Map(dest => dest.JobTitle, src => src.JobPosition.Title);
            config.NewConfig<ApplicationUser, ChangeProfileOfficeViewModel>();
            config.NewConfig<ApplicationUser, ChangeProfileLoginViewModel>()
                .Map(dest => dest.UserName, src => src.UserName);
            config.NewConfig<ApplicationUser, ChangeProfileViewModel>().TwoWays();

            config.NewConfig<ApplicationUser, ApplicationUserReturnViewModel>()
                .Map(dest => dest.FullName, src => $"{src.FirstName} {src.LastName}");

            config.NewConfig<ApplicationUser, ApplicationUserProfileViewModel>();
            config.NewConfig<ApplicationUser, ApplicationUserPersonalInfoViewModel>();
            config.NewConfig<ApplicationUser, ApplicationUserJobInfoViewModel>()
                .Ignore(dest => dest.Roles)
                .Map(dest => dest.Projects, src => src.Projects);
            config.NewConfig<ApplicationUser, ApplicationUserLoginInfoViewModel>();
            config.NewConfig<ApplicationUser, ApplicationUserOfficeInfoViewModel>();
            config.NewConfig<ApplicationUser, ApplicationUserShroomsInfoViewModel>()
                .Map(dest => dest.DailyMailingHour, src => src.Settings.DailyMailingHour);
            config.NewConfig<ApplicationUser, ManagerMiniViewModel>();
            config.NewConfig<ApplicationUser, ApplicationUserAutoCompleteViewModel>()
                .Map(dest => dest.FullName, src => src.FirstName + " " + src.LastName);
            config.NewConfig<ApplicationUser, AbstractViewModel>();
        }

        private static void CreateViewModelToEntityMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationUserDto, ApplicationUser>();

            config.NewConfig<ApplicationUserViewModel, ApplicationUser>()
                .PreserveReference(true);

            config.NewConfig<ChangeProfileInfoViewModel, ApplicationUser>()
                .Ignore(
                    dest => dest.Room,
                    dest => dest.Certificates,
                    dest => dest.Exams,
                    dest => dest.QualificationLevel,
                    dest => dest.Organization,
                    dest => dest.OrganizationId);

            config.NewConfig<ChangeProfileOfficeViewModel, ApplicationUser>()
                .Ignore(
                    dest => dest.Room,
                    dest => dest.RoomId,
                    dest => dest.Certificates,
                    dest => dest.Exams,
                    dest => dest.QualificationLevel,
                    dest => dest.OrganizationId);

            config.NewConfig<ChangeProfileLoginViewModel, ApplicationUser>()
                .Map(dest => dest.UserName, src => src.UserName);

            config.NewConfig<ApplicationUserPutJobInfoViewModel, ApplicationUser>()
                .Ignore(dest => dest.Certificates);

            config.NewConfig<RegisterViewModel, ApplicationUser>();
            config.NewConfig<ApplicationUserPutPersonalInfoViewModel, ApplicationUser>();
            config.NewConfig<ApplicationUserPutOfficeInfoViewModel, ApplicationUser>();
            config.NewConfig<ApplicationUserShroomsInfoViewModel, ApplicationUser>();
        }

        private static void CreateMinimalMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationUser, ApplicationUserMinimalDto>();

            // CommitteePostDto -> Committee maps Leads and Delegates through this one. Without the Ignore, Mapster maps the
            // JobPosition string onto the JobPosition entity and throws InvalidCastException.
            config.NewConfig<ApplicationUserMinimalDto, ApplicationUser>()
                .Ignore(dest => dest.JobPosition);

            config.NewConfig<ApplicationUserMinimalDto, ApplicationUserMinimalViewModel>();
            config.NewConfig<ApplicationUserMinimalViewModel, ApplicationUserMinimalDto>();
            config.NewConfig<ApplicationUser, ApplicationUserMinimalViewModel>();
        }

        private static void CreateIdMappings(TypeAdapterConfig config)
        {
            config.NewConfig<ApplicationUserMinimalDto, string>().MapWith(src => src.Id);
            config.NewConfig<ApplicationUserViewModel, string>().MapWith(src => src.Id);
            config.NewConfig<ApplicationUser, string>().MapWith(src => src.Id);
        }
    }
}
