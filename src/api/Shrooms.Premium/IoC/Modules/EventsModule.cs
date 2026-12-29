using Microsoft.Extensions.DependencyInjection;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Premium.Domain.Services.Email.Event;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Premium.Domain.Services.Events.Calendar;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;
using Shrooms.Premium.Domain.Services.Events.Export;
using Shrooms.Premium.Domain.Services.Events.List;
using Shrooms.Premium.Domain.Services.Events.Participation;
using Shrooms.Premium.Domain.Services.Events.Utilities;

namespace Shrooms.Premium.IoC.Modules
{
    public static class EventsModule
    {
        public static IServiceCollection AddPremiumEvents(this IServiceCollection services)
        {
            services.AddScoped<IEventService, EventService>();
            services.AddScoped<IEventNotificationService, EventNotificationService>();
            services.AddScoped<IEventExportService, EventExportService>();
            services.AddScoped<IEventListingService, EventListingService>();
            services.AddScoped<IEventCalendarService, EventCalendarService>();
            services.AddScoped<IGoogleCalendarSettingsProvider, GoogleCalendarSettingsProvider>();
            services.AddScoped<IEventCalendarSyncScheduler, EventCalendarSyncScheduler>();
            services.AddScoped<IEventCalendarSyncService, EventCalendarSyncService>();
            services.AddSingleton<IGoogleCalendarClientFactory, GoogleCalendarClientFactory>();
            services.AddScoped<IEventUtilitiesService, EventUtilitiesService>();
            services.AddScoped<IEventValidationService, EventValidationService>();
            services.AddScoped<IEventParticipationService, EventParticipationService>();
            services.AddScoped<IEventQuestionWriter, EventQuestionWriter>();
            services.AddScoped<IEventCancellationWriter, EventCancellationWriter>();
            services.AddScoped<IEventCancellationLock, EventCancellationLock>();
            services.AddScoped<IEventCancelledEmailSender, EventCancelledEmailSender>();
            services.AddScoped<IEventQuestionStructureValidator, EventQuestionStructureValidator>();
            services.AddScoped<IEventAnswerValidator, EventAnswerValidator>();
            services.AddScoped<ISharedEventSummaryService, SharedEventSummaryService>();
            return services;
        }
    }
}