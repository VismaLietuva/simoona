using Mapster;
using Newtonsoft.Json;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events.Reminders;
using Shrooms.Premium.DataTransferObjects.Models.OfficeMap;
using Shrooms.Premium.Presentation.WebViewModels.Events;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="EventsProfile"/> AutoMapper profile.</summary>
    public class EventsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
            CreateEventsModelMappings(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<OfficeDto, EventOfficeViewModel>();
            config.NewConfig<EventTypeDto, EventTypeViewModel>();
            config.NewConfig<EventListItemDto, EventListItemViewModel>()
                .Map(dest => dest.OfficeIds, src => src.Offices == null || src.Offices.Value == null ? null : JsonConvert.DeserializeObject<string[]>(src.Offices.Value));
            config.NewConfig<EventDetailsListItemDto, EventDetailsListItemViewModel>();
            config.NewConfig<FoodTeamEventDto, FoodTeamEventViewModel>();
            config.NewConfig<FoodTeamWidgetDto, FoodTeamWidgetViewModel>();
            config.NewConfig<EventOptionDto, EventOptionViewModel>();
            config.NewConfig<EventDetailsDto, EventDetailsViewModel>()
                .Ignore(dest => dest.Comments)
                .Map(dest => dest.OfficesName, src => src.Offices == null ? null : src.Offices.OfficeNames);

            config.NewConfig<NewEventOptionDto, NewEventOptionViewModel>();
            config.NewConfig<NewEventOptionViewModel, NewEventOptionDto>();

            config.NewConfig<EventFilteredArgsViewModel, EventFilteredArgsDto>()
                .Ignore(dest => dest.TypeIdParsed, dest => dest.OfficeIdParsed);

            config.NewConfig<EventDetailsOptionDto, EventDetailsOptionViewModel>();
            config.NewConfig<EventDetailsParticipantDto, EventDetailsParticipantViewModel>();
            config.NewConfig<EventDetailsQuestionDto, EventDetailsQuestionViewModel>();
            config.NewConfig<EventDetailsQuestionOptionDto, EventDetailsQuestionOptionViewModel>();
            config.NewConfig<EventVisitedReportDto, EventVisitedReportViewModel>();
            config.NewConfig<EventProjectReportDto, EventProjectReportViewModel>();
            config.NewConfig<EventParticipantReportDto, EventParticipantReportViewModel>();

            config.NewConfig<EventEditDetailsDto, EventEditDetailsViewModel>()
                .Map(dest => dest.OfficeIds, src => src.Offices == null || src.Offices.Value == null ? null : JsonConvert.DeserializeObject<string[]>(src.Offices.Value));
            config.NewConfig<EventOptionsDto, EventOptionsViewModel>();

            // Read side. Id is non-null on anything that came out of the database, so the
            // nullable write-side Id is flattened here rather than leaking a null to the client.
            config.NewConfig<EventQuestionStructureDto, EventSignUpQuestionViewModel>()
                .Map(dest => dest.Id, src => src.Id ?? 0);

            config.NewConfig<EventQuestionOptionStructureDto, EventSignUpOptionViewModel>()
                .Map(dest => dest.Id, src => src.Id ?? 0);

            config.NewConfig<EventQuestionStructureDto, EventQuestionViewModel>()
                .Map(dest => dest.ShowIf, src =>
                    src.ShowIfOptionId == null && src.ShowIfOptionClientId == null
                        ? null
                        : new EventQuestionConditionViewModel
                        {
                            OptionId = src.ShowIfOptionId,
                            OptionClientId = src.ShowIfOptionClientId
                        })
                .Map(dest => dest.ShowIfOptionId, src => src.ShowIfOptionId);

            // Answers is assigned by the controller: a null source collection must not arrive as an
            // empty destination one, which would erase the difference between "omitted" (keep the
            // stored answers) and an empty array (clear them).
            config.NewConfig<EventChangeOptionViewModel, EventChangeOptionsDto>()
                .Ignore(dest => dest.Answers)
                .IgnoreUserOrgDto();

            config.NewConfig<EventOfficesDto, EventOfficesViewModel>();
            config.NewConfig<EventReportDetailsDto, EventReportDetailsViewModel>();

            config.NewConfig<EventReminderDto, EventReminderViewModel>();
            config.NewConfig<EventReminderDetailsDto, EventReminderDetailsViewModel>()
                .Map(dest => dest.IsDisabled, src => src.RemindedCount > 0);
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CreateEventViewModel, CreateEventDto>()
                .Ignore(dest => dest.Id, dest => dest.Offices)
                .IgnoreUserOrgDto();
            config.NewConfig<UpdateEventViewModel, EditEventDto>()
                .IgnoreUserOrgDto()
                .Ignore(dest => dest.Offices);
            config.NewConfig<MyEventsOptionsViewModel, MyEventsOptionsDto>();
            config.NewConfig<EventSearchOptionsViewModel, EventSearchOptionsDto>();
            // Answers is assigned by the controller for the same reason as on
            // EventChangeOptionViewModel: a null collection must not arrive as an empty one.
            config.NewConfig<EventJoinViewModel, EventJoinDto>()
                .Ignore(dest => dest.Answers, dest => dest.ParticipantIds)
                .IgnoreUserOrgDto();
            config.NewConfig<EventJoinMultipleViewModel, EventJoinDto>()
                .Ignore(dest => dest.Answers, dest => dest.AttendComment)
                .IgnoreUserOrgDto();
            config.NewConfig<EventOptionViewModel, EventOptionDto>();

            config.NewConfig<EventQuestionOptionViewModel, EventQuestionOptionStructureDto>().TwoWays();

            // A present but empty ShowIf must not read as "no condition": that would silently
            // clear a stored condition and turn a hidden question into an always-visible one.
            // Fall back to the scalar the read shape emits whenever ShowIf names nothing.
            config.NewConfig<EventQuestionViewModel, EventQuestionStructureDto>()
                .Map(dest => dest.ShowIfOptionId, src =>
                    src.ShowIf == null || (src.ShowIf.OptionId == null && src.ShowIf.OptionClientId == null)
                        ? src.ShowIfOptionId
                        : src.ShowIf.OptionId)
                .Map(dest => dest.ShowIfOptionClientId, src => src.ShowIf == null ? null : src.ShowIf.OptionClientId);

            // Both id collections are assigned by the controller: on this endpoint an omitted array
            // means "keep what is stored", which null-to-empty collection mapping would turn into "clear it".
            config.NewConfig<UpdateAttendStatusViewModel, UpdateAttendStatusDto>()
                .Ignore(dest => dest.ChosenOptions, dest => dest.Answers)
                .IgnoreUserOrgDto();

            config.NewConfig<EventDetailsOptionViewModel, EventDetailsOptionDto>();
            config.NewConfig<EventDetailsParticipantViewModel, EventDetailsParticipantDto>();
            config.NewConfig<EventVisitedReportViewModel, EventVisitedReportDto>();
            config.NewConfig<EventProjectReportViewModel, EventProjectReportDto>();
            config.NewConfig<EventParticipantReportViewModel, EventParticipantReportDto>();

            config.NewConfig<CreateEventTypeViewModel, CreateEventTypeDto>().IgnoreUserOrgDto();
            config.NewConfig<UpdateEventTypeViewModel, UpdateEventTypeDto>().IgnoreUserOrgDto();
            config.NewConfig<EventParticipantsReportListingArgsViewModel, EventParticipantsReportListingArgsDto>();
            config.NewConfig<EventReportListingArgsViewModel, EventReportListingArgsDto>();
            config.NewConfig<EventParticipantVisitedEventsListingArgsViewModel, EventParticipantVisitedEventsListingArgsDto>();
            config.NewConfig<EventReminderViewModel, EventReminderDto>();
        }

        private static void CreateEventsModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<Event, Event>()
                .Ignore(dest => dest.Id, dest => dest.EventParticipants);
        }
    }
}
