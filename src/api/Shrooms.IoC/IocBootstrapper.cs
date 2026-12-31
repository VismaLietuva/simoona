using Mapster;
using MapsterMapper;
using Microsoft.Extensions.DependencyInjection;
using Razor.Templating.Core;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.DAL;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Email.Posting;
using Shrooms.Domain.Services.FeatureFlags;
using Shrooms.Domain.Services.Impersonate;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.McpOAuth;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Domain.Services.Projects;
using Shrooms.Domain.Services.SyncTokens;
using Shrooms.Domain.ServiceValidators.Validators.UserAdministration;
using Shrooms.Infrastructure.Email;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.IoC.Modules;
using Shrooms.Premium.IoC.Modules;
using Shrooms.Presentation.ModelMappings.MapsterSetup;

namespace Shrooms.IoC
{
    public static class IocBootstrapper
    {
        public static IServiceCollection AddShrooms(this IServiceCollection services)
        {
            // Core registrations
            services.AddScoped<IUnitOfWork2, UnitOfWork2>();
            services.AddScoped<IUnitOfWork, EfUnitOfWork>();
            services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
            services.AddScoped<IAsyncRunner, AsyncRunner>();
            services.AddScoped<ITenantNameContainer, TenantNameContainer>();

            services.AddScoped<IMailingService, MailingService>();
            services.AddScoped<IMailSendingService, SmtpService>();
            services.AddScoped<IPostNotificationService, PostNotificationService>();
            services.AddScoped<ICommentNotificationService, CommentNotificationService>();
            services.AddScoped<IEmailMarkdownRenderer, EmailMarkdownRenderer>();
            services.AddScoped<IPermissionService, PermissionService>();
            services.AddScoped<ISyncTokenService, SyncTokenService>();
            services.AddScoped<IJwtTokenService, JwtTokenService>();
            services.AddScoped<IUserClaimsFactory, UserClaimsFactory>();
            services.AddScoped<ISessionStampService, SessionStampService>();
            services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
            services.AddScoped<IMcpAccessService, McpAccessService>();
            services.AddScoped<IMcpOAuthGrantService, McpOAuthGrantService>();
            services.AddScoped<IImpersonateService, ImpersonateService>();
            services.AddScoped<IUserAdministrationValidator, UserAdministrationValidator>();
            services.AddScoped<IOrganizationService, OrganizationService>();
            services.AddScoped<IProjectsService, ProjectsService>();
            services.AddScoped<IFeatureFlagService, FeatureFlagService>();

            // Modules
            services.AddIdentityRegistrations();
            services.AddInfrastructure();
            services.AddWall();
            services.AddKudos();
            services.AddKudosBasket();
            services.AddWebHookCallbacks();
            services.AddRefreshTokens();
            services.AddExternalLinks();
            services.AddRoles();
            services.AddMonitors();
            services.AddSupport();
            services.AddAdministrationUsers();
            services.AddJobs();
            services.AddVideoLibrary();
            services.AddFilterPresets();
            services.AddBlacklistUsers();
            services.AddCustomEmoji();
            services.AddPolls();
            services.AddSeats();
            services.AddEmployees();
            services.AddWidgets();
            services.AddShroomsServices();

            // Premium modules
            services.AddPremiumBackgroundWorkers();
            services.AddPremiumBadges();
            services.AddPremiumBooks();
            services.AddPremiumCommittee();
            services.AddPremiumGroup();
            services.AddPremiumEvents();
            services.AddPremiumKudosShop();
            services.AddPremiumLottery();
            services.AddPremiumOfficeMap();
            services.AddPremiumOrganizationalStructure();
            services.AddPremiumServiceRequest();
            services.AddPremiumServices();
            services.AddPremiumUserEvents();
            services.AddPremiumVacation();
            services.AddPremiumTimeRegistration();
            services.AddPremiumInventory();
            services.AddPremiumWebHookCallbacks();

            // Mapster. The config compiles each pair on first use and caches it, so one instance serves the whole app.
            // The global settings are for a stray Adapt() call, so it maps like the injected IMapper.
            MapsterSettings.ApplyToGlobalSettings();
            services.AddSingleton<TypeAdapterConfig>(_ => MapsterConfiguration.Create());
            services.AddSingleton<IMapper>(provider => new ShroomsMapper(provider.GetRequiredService<TypeAdapterConfig>()));

            // Must come after every other registration so views can resolve injected services.
            services.AddRazorTemplating();

            return services;
        }
    }
}
