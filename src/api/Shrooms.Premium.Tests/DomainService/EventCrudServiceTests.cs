using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Shrooms.Premium.Tests.Mocks;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events.Reminders;
using Shrooms.Premium.Domain.DomainExceptions.Event;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Premium.Domain.Services.Events.Participation;
using Shrooms.Premium.Domain.Services.Events.Utilities;
using Shrooms.Premium.Domain.Services.OfficeMap;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService
{
    public class EventCrudServiceTests
    {
        private DbSet<Event> _eventsDbSet;
        private DbSet<EventReminder> _eventRemindersDbSet;
        private DbSet<Office> _officeDbSet;
        private DbSet<EventType> _eventTypesDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<EventOption> _eventOptionsDbSet;

        private IUnitOfWork2 _uow;
        private IWallService _wallService;
        private IEventService _eventService;
        private IEventParticipationService _eventParticipationService;
        private PassThroughEventSeatLock _seatLock;
        private ISystemClock _systemClockMock;
        private IPermissionService _permissionService;
        private ISystemClock _systemClock;

        [SetUp]
        public void TestInitializer()
        {
            _uow = Substitute.For<IUnitOfWork2>();

            _eventsDbSet = _uow.MockDbSetForAsync<Event>();
            _officeDbSet = _uow.MockDbSetForAsync<Office>();
            _eventOptionsDbSet = _uow.MockDbSetForAsync<EventOption>();
            _usersDbSet = _uow.MockDbSetForAsync<ApplicationUser>();
            _eventTypesDbSet = _uow.MockDbSetForAsync<EventType>();
            _eventRemindersDbSet = _uow.MockDbSetForAsync<EventReminder>();

            _permissionService = Substitute.For<IPermissionService>();
            _systemClockMock = Substitute.For<ISystemClock>();
            _wallService = Substitute.For<IWallService>();
            _systemClock = Substitute.For<ISystemClock>();

            _eventParticipationService = Substitute.For<IEventParticipationService>();
            var eventUtilitiesService = Substitute.For<IEventUtilitiesService>();
            var eventValidationService = new EventValidationService(_systemClockMock);
            var officeMapService = Substitute.For<IOfficeMapService>();
            var markdownConverter = Substitute.For<IMarkdownConverter>();
            var eventQuestionWriter = Substitute.For<IEventQuestionWriter>();

            _seatLock = new PassThroughEventSeatLock();
            _eventService = new EventService(
                _uow,
                _permissionService,
                eventUtilitiesService,
                eventValidationService,
                _eventParticipationService,
                _wallService,
                markdownConverter,
                officeMapService,
                _systemClock,
                eventQuestionWriter,
                _seatLock);
        }

        [Test]
        public async Task Should_Delete_Event()
        {
            var eventId = MockEventDelete();
            var userAndOrganization = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "eventHostId"
            };

            await _eventService.DeleteAsync(eventId, userAndOrganization);
            _eventsDbSet.Received(1).Remove(Arg.Is<Event>(x => x.Id == eventId));
        }

        [Test]
        public async Task Should_Return_Event_For_Update()
        {
            var eventId = MockEventWithAllChildEntities();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userParticipant2"
            };

            var result = await _eventService.GetEventForEditingAsync(eventId, userOrg);
            ClassicAssert.AreEqual(2, result.Options.Count());
            ClassicAssert.NotNull(result.Location);
            ClassicAssert.NotNull(result.Name);
            ClassicAssert.NotNull(result.ImageName);
            ClassicAssert.NotNull(result.HostUserFullName);
            ClassicAssert.NotNull(result.Reminders);
            ClassicAssert.NotNull(result.HostUserId);
            ClassicAssert.AreEqual(1, result.MaxOptions);
            ClassicAssert.AreEqual(3, result.MaxParticipants);
            ClassicAssert.NotNull(result.Description);
        }

        [Test]
        public async Task Should_Return_Event_Types_For_Update()
        {
            var eventId = MockEventWithAllChildEntities();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userParticipant2"
            };

            var result = await _eventService.GetEventForEditingAsync(eventId, userOrg);
            ClassicAssert.AreEqual(3, result.TypeId);
        }

        [Test]
        public async Task Should_Return_Created_Event_Without_Options()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 0,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>(),
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.CreateEventAsync(newEvent);
            _eventsDbSet.Received(1).Add(Arg.Any<Event>());
            _eventOptionsDbSet.Received(0).Add(Arg.Any<EventOption>());
        }

        [Test]
        public async Task Should_Return_Created_Event_With_Wall()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 0,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>(),
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.CreateEventAsync(newEvent);
            await _wallService.Received(1)
                .CreateNewWallAsync(Arg.Is<CreateWallDto>(x =>
                    x.Name == newEvent.Name &&
                    x.Access == WallAccess.Private &&
                    x.Type == WallType.Events &&
                    x.ModeratorsIds.Count() == 1 &&
                    x.ModeratorsIds.Any(y => y == newEvent.ResponsibleUserId)));
        }

        [Test]
        public async Task Should_Return_Created_Event_With_Options()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                },
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.CreateEventAsync(newEvent);
            _eventsDbSet.Received(1).Add(Arg.Any<Event>());
            _eventOptionsDbSet.Received(2).Add(Arg.Any<EventOption>());
        }

        [Test]
        public async Task Should_Return_Validation_Exception_For_Option_Duplicates()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventOptionsCantDuplicate));
        }

        [Test]
        public async Task Should_Return_User_Validation_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "2",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventResponsiblePersonDoesNotExistCode));
        }

        [Test]
        public async Task Should_Return_Event_Type_Validation_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 100,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventTypeDoesNotExistCode));
        }

        [Test]
        public async Task Should_Throw_Registration_Deadline_Expiration_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            _systemClockMock.UtcNow.Returns(DateTime.Parse("2016-04-05"));
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.Parse("2016-04-10"),
                StartDate = DateTime.Parse("2016-04-09"),
                RegistrationDeadlineDate = DateTime.Parse("2016-04-04"),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventRegistrationDeadlineIsExpired));
        }

        [Test]
        public async Task Should_Return_Registration_Deadline_Greater_Than_End_Date_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            _systemClockMock.UtcNow.Returns(DateTime.Parse("2016-04-05"));
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.Parse("2016-04-10"),
                StartDate = DateTime.Parse("2016-04-06"),
                RegistrationDeadlineDate = DateTime.Parse("2016-04-11"),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventRegistrationDeadlineGreaterThanEndDateCode));
        }

        [Test]
        public async Task Should_Return_Start_End_Date_Validation_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(1),
                StartDate = DateTime.UtcNow.AddHours(2),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventStartDateGreaterThanEndDateCode));
        }

        [Test]
        public async Task Should_Return_MaxChoices_Validation_Exception_While_Creating_Event()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(3),
                StartDate = DateTime.UtcNow.AddHours(2),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 0,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.CreateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventNeedToHaveMaxChoiceCode));
        }

        [Test]
        public async Task Should_Return_No_Event_Exception_While_Updating_Event()
        {
            MockUsers();
            MockEventTypes();
            MockEventsListTest();
            var newEvent = new EditEventDto
            {
                Id = Guid.NewGuid().ToString(),
                ResetParticipantList = false,
                EndDate = DateTime.UtcNow.AddHours(3),
                StartDate = DateTime.UtcNow.AddHours(2),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 0,
                MaxParticipants = 1,
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>
                {
                    new EventOptionDto
                    {
                        Id = 1,
                        Option = "edited1"
                    },
                    new EventOptionDto
                    {
                        Id = 2,
                        Option = "edited2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.UpdateEventAsync(newEvent));
            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventDoesNotExistCode));
        }

        [Test]
        public async Task Should_Return_No_Permission_Exception_While_Updating_Event()
        {
            MockPermissionService(_permissionService);
            MockUsers();
            MockEventTypes();
            var eventsGuids = MockEventsListTest();
            var newEvent = new EditEventDto
            {
                Id = eventsGuids[0].ToString(),
                UserId = "2",
                ResetParticipantList = false,
                EndDate = DateTime.UtcNow.AddHours(3),
                StartDate = DateTime.UtcNow.AddHours(2),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 0,
                MaxParticipants = 1,
                OrganizationId = 2,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>
                {
                    new EventOptionDto
                    {
                        Id = 1,
                        Option = "edited1"
                    },
                    new EventOptionDto
                    {
                        Id = 2,
                        Option = "edited2"
                    }
                }
            };
            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.UpdateEventAsync(newEvent));
            Assert.That(PremiumErrorCodes.EventDontHavePermissionCode, Is.EqualTo(ex.Message));
        }

        [Test]
        public async Task Should_Return_Updated_Event()
        {
            MockPermissionService(_permissionService);
            MockUsers();
            MockEventTypes();
            var eventsGuids = MockEventsListTest();
            MockEventOptions();

            var newEvent = new EditEventDto
            {
                Id = eventsGuids[0].ToString(),
                UserId = "1",
                ResetParticipantList = false,
                EndDate = DateTime.UtcNow.AddHours(3),
                StartDate = DateTime.UtcNow.AddHours(2),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Offices = new EventOfficesDto { OfficeNames = new List<string> { "office" } },
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                OrganizationId = 2,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto
                    {
                        Option = "Type1"
                    },
                    new NewEventOptionDto
                    {
                        Option = "Type2"
                    }
                },
                EditedOptions = new List<EventOptionDto>
                {
                    new EventOptionDto
                    {
                        Id = 1,
                        Option = "Edited1"
                    },
                    new EventOptionDto
                    {
                        Id = 2,
                        Option = "Edited2"
                    }
                },
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.UpdateEventAsync(newEvent);

            _eventOptionsDbSet.Received(0).Remove(Arg.Any<EventOption>());
            _eventOptionsDbSet.Received(2).Add(Arg.Any<EventOption>());
            await _uow.Received(1).SaveChangesAsync(false);
        }

        // Regression test for the reported bug: MapToEventEditDetailsDto used to leak
        // question-owned options into the flat Options list, the client echoed them back as
        // EditedOptions, and UpdateEventAsync's totalOptionsProvided count made
        // CheckIfCreatingEventHasNoChoices throw even though MaxChoices == 0 is correct for a
        // question-only event. This chains GetEventForEditingAsync into UpdateEventAsync, the
        // same way the real host-edit flow does, so it fails before the fix and passes after.
        [Test]
        public async Task Should_Not_Throw_MaxChoice_Exception_When_Updating_Question_Only_Event()
        {
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var questionOptions = new List<EventOption>
            {
                new EventOption { Id = 101, Option = "Pizza", QuestionId = 5, EventId = eventId },
                new EventOption { Id = 102, Option = "Pasta", QuestionId = 5, EventId = eventId }
            };

            var question = new EventQuestion
            {
                Id = 5,
                EventId = eventId,
                Title = "Pick your dish",
                Order = 0,
                SelectType = EventQuestionSelectType.Single,
                IsRequired = true,
                Options = questionOptions
            };

            var @event = new Event
            {
                Id = eventId,
                StartDate = DateTime.UtcNow.AddDays(4),
                EndDate = DateTime.UtcNow.AddDays(4),
                Created = DateTime.UtcNow,
                ResponsibleUserId = users.First().Id,
                ResponsibleUser = users.First(),
                EventRecurring = EventRecurrenceOptions.None,
                ImageName = "imageUrl",
                Name = "Question-only event",
                Place = "City",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                EventOptions = questionOptions,
                EventQuestions = new List<EventQuestion> { question },
                EventParticipants = new List<EventParticipant>(),
                Offices = $"[\"{office.Id}\"]",
                RegistrationDeadline = DateTime.UtcNow,
                MaxChoices = 0,
                EventType = eventTypes.Last(),
                EventTypeId = eventTypes.Last().Id,
                Reminders = new List<EventReminder>()
            };
            _eventsDbSet.SetDbSetDataForAsync(new[] { @event });

            var userOrg = new UserAndOrganizationDto { OrganizationId = 1, UserId = users.First().Id };
            var editDetails = await _eventService.GetEventForEditingAsync(eventId, userOrg);

            var editDto = new EditEventDto
            {
                Id = eventId.ToString(),
                UserId = users.First().Id,
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Question-only event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto { OfficeNames = new List<string> { office.Name } },
                RegistrationDeadlineDate = @event.RegistrationDeadline,
                MaxOptions = editDetails.MaxOptions,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = editDetails.Options.Select(o => new EventOptionDto { Id = o.Id, Option = o.Option, Rule = o.Rule }),
                Reminders = new List<EventReminderDto>()
            };

            await Assert.DoesNotThrowAsync(async () => await _eventService.UpdateEventAsync(editDto));
        }

        // Question-owned options must never be hard-deleted through the legacy option edit path:
        // once MapToEventEditDetailsDto stops leaking them into EditedOptions, a naive
        // "anything not in EditedOptions gets removed" sweep would delete every question's
        // options on the host's very next save. Only legacy (QuestionId == null) options may be
        // removed here; question-owned rows belong solely to EventQuestionWriter.
        [Test]
        public async Task Should_Not_Remove_Question_Owned_Options_When_Editing_Event()
        {
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var legacyOptionKept1 = new EventOption { Id = 1, Option = "Legacy kept 1", QuestionId = null };
            var legacyOptionKept2 = new EventOption { Id = 2, Option = "Legacy kept 2", QuestionId = null };
            var legacyOptionRemoved = new EventOption { Id = 3, Option = "Legacy removed", QuestionId = null };
            var questionOption1 = new EventOption { Id = 101, Option = "Pizza", QuestionId = 5 };
            var questionOption2 = new EventOption { Id = 102, Option = "Pasta", QuestionId = 5 };

            var @event = new Event
            {
                Id = eventId,
                StartDate = DateTime.UtcNow.AddDays(4),
                EndDate = DateTime.UtcNow.AddDays(4),
                Created = DateTime.UtcNow,
                ResponsibleUserId = users.First().Id,
                ResponsibleUser = users.First(),
                EventRecurring = EventRecurrenceOptions.None,
                ImageName = "imageUrl",
                Name = "Dinner event",
                Place = "City",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                EventOptions = new List<EventOption> { legacyOptionKept1, legacyOptionKept2, legacyOptionRemoved, questionOption1, questionOption2 },
                EventParticipants = new List<EventParticipant>(),
                Offices = $"[\"{office.Id}\"]",
                RegistrationDeadline = DateTime.UtcNow,
                MaxChoices = 1,
                EventType = eventTypes.Last(),
                EventTypeId = eventTypes.Last().Id,
                Reminders = new List<EventReminder>()
            };
            _eventsDbSet.SetDbSetDataForAsync(new[] { @event });

            var editDto = new EditEventDto
            {
                Id = eventId.ToString(),
                UserId = users.First().Id,
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Dinner event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto { OfficeNames = new List<string> { office.Name } },
                RegistrationDeadlineDate = @event.RegistrationDeadline,
                MaxOptions = 1,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>
                {
                    new EventOptionDto { Id = legacyOptionKept1.Id, Option = "Legacy kept 1 edited" },
                    new EventOptionDto { Id = legacyOptionKept2.Id, Option = "Legacy kept 2 edited" }
                },
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.UpdateEventAsync(editDto);

            _eventOptionsDbSet.Received(1).Remove(legacyOptionRemoved);
            _eventOptionsDbSet.DidNotReceive().Remove(questionOption1);
            _eventOptionsDbSet.DidNotReceive().Remove(questionOption2);
            _eventOptionsDbSet.DidNotReceive().Remove(legacyOptionKept1);
            _eventOptionsDbSet.DidNotReceive().Remove(legacyOptionKept2);
        }

        [Test]
        public async Task Should_Not_Remove_A_Legacy_Option_That_A_Question_Is_Adopting()
        {
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var adopted = new EventOption { Id = 1, EventId = eventId, Option = "Pizza", QuestionId = null };
            var abandoned = new EventOption { Id = 2, EventId = eventId, Option = "Sushi", QuestionId = null };

            var @event = new Event
            {
                Id = eventId,
                StartDate = DateTime.UtcNow.AddDays(4),
                EndDate = DateTime.UtcNow.AddDays(4),
                Created = DateTime.UtcNow,
                ResponsibleUserId = users.First().Id,
                ResponsibleUser = users.First(),
                EventRecurring = EventRecurrenceOptions.None,
                ImageName = "imageUrl",
                Name = "Dinner event",
                Place = "City",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                EventOptions = new List<EventOption> { adopted, abandoned },
                EventParticipants = new List<EventParticipant>(),
                Offices = $"[\"{office.Id}\"]",
                RegistrationDeadline = DateTime.UtcNow,
                MaxChoices = 1,
                EventType = eventTypes.Last(),
                EventTypeId = eventTypes.Last().Id,
                Reminders = new List<EventReminder>()
            };
            _eventsDbSet.SetDbSetDataForAsync(new[] { @event });

            var editDto = new EditEventDto
            {
                Id = eventId.ToString(),
                UserId = users.First().Id,
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Dinner event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto { OfficeNames = new List<string> { office.Name } },
                RegistrationDeadlineDate = @event.RegistrationDeadline,
                MaxOptions = 0,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>(),
                Questions = new List<EventQuestionStructureDto>
                {
                    new EventQuestionStructureDto
                    {
                        Id = null,
                        ClientId = "q:legacy",
                        Title = "Choose your options",
                        Order = 0,
                        SelectType = EventQuestionSelectType.Single,
                        IsRequired = true,
                        Options = new List<EventQuestionOptionStructureDto>
                        {
                            new EventQuestionOptionStructureDto { Id = adopted.Id, Name = "Pizza", Order = 0 }
                        }
                    }
                },
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.UpdateEventAsync(editDto);

            _eventOptionsDbSet.DidNotReceive().Remove(adopted);
            _eventOptionsDbSet.Received(1).Remove(abandoned);
        }

        private List<EventType> MockEventTypes()
        {
            var types = new List<EventType>
            {
                new EventType
                {
                    Id = 1,
                    Name = "type1",
                    OrganizationId = 2
                },
                new EventType
                {
                    Id = 2,
                    Name = "type2",
                    OrganizationId = 2
                },
                new EventType
                {
                    Id = 3,
                    Name = "type3",
                    OrganizationId = 2
                },
                new EventType
                {
                    Id = 4,
                    Name = "type4",
                    OrganizationId = 3
                }
            };
            _eventTypesDbSet.SetDbSetDataForAsync(types.AsQueryable());
            return types;
        }

        [Test]
        public async Task Should_Create_Event_Notification()
        {
            var users = MockUsers();
            MockEventTypes();
            MockEventOptions();
            var startDate = DateTime.UtcNow;
            var createDto = new CreateEventDto
            {
                Name = "Event",
                ImageName = "event-image-id",
                StartDate = startDate,
                EndDate = startDate.AddDays(20),
                RegistrationDeadlineDate = startDate,
                Recurrence = EventRecurrenceOptions.None,
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                Location = "new york",
                MaxParticipants = EventsConstants.EventMaxParticipants,
                MaxVirtualParticipants = EventsConstants.EventMaxParticipants,
                ResponsibleUserId = users.First().Id,
                NewOptions = new List<NewEventOptionDto>(),
                TypeId = 1,
                MaxOptions = 0,
                OrganizationId = 1,
                Reminders = new List<EventReminderDto>
                {
                    new EventReminderDto
                    {
                        RemindBeforeInDays = 10,
                        Type = EventReminderType.Start
                    }
                }
            };
            _systemClock.UtcNow.Returns(startDate.AddDays(-10));

            await _eventService.CreateEventAsync(createDto);

            _eventsDbSet.Received(1).Add(Arg.Is<Event>(e => e.Reminders.Any()));
        }

        [Test]
        public async Task Should_Not_Create_Event_Notification()
        {
            var users = MockUsers();
            MockEventTypes();
            MockEventOptions();
            var startDate = DateTime.UtcNow;
            var createDto = new CreateEventDto
            {
                Name = "Event",
                ImageName = "event-image-id",
                StartDate = startDate,
                EndDate = startDate.AddDays(20),
                RegistrationDeadlineDate = startDate,
                Recurrence = EventRecurrenceOptions.None,
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                Location = "new york",
                MaxParticipants = EventsConstants.EventMaxParticipants,
                MaxVirtualParticipants = EventsConstants.EventMaxParticipants,
                ResponsibleUserId = users.First().Id,
                NewOptions = new List<NewEventOptionDto>(),
                TypeId = 1,
                MaxOptions = 0,
                OrganizationId = 1,
                Reminders = new List<EventReminderDto>()
            };

            await _eventService.CreateEventAsync(createDto);

            _eventsDbSet.Received(1).Add(Arg.Is<Event>(e => !e.Reminders.Any()));
        }

        [Test]
        public async Task Should_Reset_OneTime_Event_RegistrationDeadline_Reminder()
        {
            // Arrange
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            MockEventOptions();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var reminder = new EventReminder
            {
                EventId = eventId,
                IsReminded = true,
                Type = EventReminderType.Deadline,
                RemindBeforeInDays = 20
            };
            var reminders = new List<EventReminder> { reminder };
            var @event = MockOneTimeEvent(users, eventTypes, office, eventId, reminders);

            var editDto = new EditEventDto
            {
                Id = @event.Id.ToString(),
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Drinking event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto
                {
                    OfficeNames = new[] { office.Name },
                    Value = $"[\"{office.Id}\"]"
                },
                RegistrationDeadlineDate = @event.RegistrationDeadline.AddDays(-10),
                MaxOptions = 1,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>(),
                UserId = users.First().Id,
                Reminders = reminders.Select(r => new EventReminderDto
                {
                    Type = r.Type,
                    RemindBeforeInDays = r.RemindBeforeInDays
                })
            };

            // Act
            await _eventService.UpdateEventAsync(editDto);

            // Assert
            ClassicAssert.IsFalse(reminder.IsReminded);
        }

        [Test]
        public async Task Should_Reset_OneTime_Event_StartDate_Reminder()
        {
            // Arrange
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            MockEventOptions();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var reminder = new EventReminder
            {
                EventId = eventId,
                IsReminded = true,
                Type = EventReminderType.Start,
                RemindBeforeInDays = 10
            };
            var reminders = new List<EventReminder> { reminder };
            var @event = MockOneTimeEvent(users, eventTypes, office, eventId, reminders);

            var editDto = new EditEventDto
            {
                Id = @event.Id.ToString(),
                StartDate = @event.StartDate.AddDays(4),
                EndDate = @event.EndDate.AddDays(4),
                ImageName = "imageUrl",
                Name = "Drinking event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto
                {
                    OfficeNames = new[] { office.Name },
                    Value = $"[\"{office.Id}\"]"
                },
                RegistrationDeadlineDate = DateTime.UtcNow,
                MaxOptions = 1,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>(),
                UserId = users.First().Id,
                Reminders = reminders.Select(r => new EventReminderDto
                {
                    Type = r.Type,
                    RemindBeforeInDays = r.RemindBeforeInDays
                })
            };

            // Act
            await _eventService.UpdateEventAsync(editDto);

            // Assert
            ClassicAssert.IsFalse(reminder.IsReminded);
        }

        [Test]
        public async Task Should_Remove_OneTime_Event_Reminder()
        {
            // Arrange
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            MockEventOptions();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();

            var reminder = new EventReminder
            {
                EventId = eventId,
                IsReminded = true,
                Type = EventReminderType.Start,
                RemindBeforeInDays = 10
            };
            var reminders = new List<EventReminder> { reminder };
            var @event = MockOneTimeEvent(users, eventTypes, office, eventId, reminders);

            var editDto = new EditEventDto
            {
                Id = @event.Id.ToString(),
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Drinking event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto
                {
                    OfficeNames = new[] { office.Name },
                    Value = $"[\"{office.Id}\"]"
                },
                RegistrationDeadlineDate = @event.StartDate,
                MaxOptions = 1,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>(),
                UserId = users.First().Id,
                Reminders = new List<EventReminderDto>()
            };

            // Act
            await _eventService.UpdateEventAsync(editDto);

            // Assert
            _eventRemindersDbSet.Received(1)
                .RemoveRange(Arg.Is<IEnumerable<EventReminder>>(r => r.Any(rr => rr.Id == reminder.Id)));
        }

        private List<ApplicationUser> MockUsers()
        {
            var users = new List<ApplicationUser>
            {
                new ApplicationUser
                {
                    Id = "1",
                    FirstName = "user3f",
                    LastName = "user3l",
                    PictureId = "test picture"
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());
            return users;
        }

        [Test]
        public async Task Should_Promote_The_Queue_After_Updating_A_Waitlist_Event()
        {
            var eventId = await UpdateOneTimeEventAsync(hasWaitlist: true);

            await _eventParticipationService.Received(1).PromoteFromWaitlistAsync(eventId, 1);
        }

        [Test]
        public async Task Should_Not_Promote_After_Updating_An_Event_Without_A_Waitlist()
        {
            await UpdateOneTimeEventAsync(hasWaitlist: false);

            await _eventParticipationService.DidNotReceiveWithAnyArgs().PromoteFromWaitlistAsync(default, default);
        }

        [Test]
        public async Task Should_Update_And_Promote_Inside_One_Seat_Lock()
        {
            var insideDuringPromotion = false;
            _eventParticipationService
                .PromoteFromWaitlistAsync(default, default)
                .ReturnsForAnyArgs(_ =>
                {
                    insideDuringPromotion = _seatLock.Inside;
                    return Task.CompletedTask;
                });

            await UpdateOneTimeEventAsync(hasWaitlist: true);

            Assert.That(_seatLock.Runs, Is.EqualTo(1));
            Assert.That(insideDuringPromotion, Is.True);
        }

        [Test]
        public void Should_Fail_The_Update_When_Promotion_Fails()
        {
            // Same transaction as the edit: the lock rolls both back, as it does for leave and expel.
            _eventParticipationService
                .PromoteFromWaitlistAsync(default, default)
                .ReturnsForAnyArgs(Task.FromException(new EventException(PremiumErrorCodes.EventIsFullCode)));

            var ex = Assert.ThrowsAsync<EventException>(() => UpdateOneTimeEventAsync(hasWaitlist: true));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsFullCode));
        }

        [Test]
        public void Should_Reject_A_Waitlist_Without_In_Person_Seats_On_Update()
        {
            var ex = Assert.ThrowsAsync<EventException>(() => UpdateOneTimeEventAsync(hasWaitlist: true, (editDto, _) => editDto.MaxParticipants = 0));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventWaitlistRequiresSeats));
        }

        [Test]
        public void Should_Reject_A_Waitlist_With_Sign_Up_Options_On_Create()
        {
            MockUsers();
            MockEventTypes();
            var newEvent = new CreateEventDto
            {
                EndDate = DateTime.UtcNow.AddHours(2),
                StartDate = DateTime.UtcNow.AddHours(1),
                Name = "Name",
                TypeId = 1,
                ImageName = "qwer",
                Recurrence = EventRecurrenceOptions.EveryDay,
                MaxOptions = 1,
                MaxParticipants = 1,
                HasWaitlist = true,
                Offices = new EventOfficesDto { Value = "[\"1\"]", OfficeNames = new List<string> { "office" } },
                OrganizationId = 1,
                ResponsibleUserId = "1",
                Location = "place",
                NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto { Option = "Type1" },
                    new NewEventOptionDto { Option = "Type2" }
                },
                Reminders = new List<EventReminderDto>()
            };

            var ex = Assert.ThrowsAsync<EventException>(() => _eventService.CreateEventAsync(newEvent));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventWaitlistNotAllowedWithSignUpOptions));
            _eventsDbSet.DidNotReceiveWithAnyArgs().Add(default);
        }

        [Test]
        public void Should_Reject_A_Waitlist_With_Sign_Up_Options_On_Update()
        {
            var ex = Assert.ThrowsAsync<EventException>(() => UpdateOneTimeEventAsync(hasWaitlist: true, (editDto, _) =>
            {
                editDto.MaxOptions = 1;
                editDto.NewOptions = new List<NewEventOptionDto>
                {
                    new NewEventOptionDto { Option = "Type1" },
                    new NewEventOptionDto { Option = "Type2" }
                };
            }));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventWaitlistNotAllowedWithSignUpOptions));
        }

        [Test]
        public void Should_Reject_Disabling_A_Waitlist_That_Has_A_Queue()
        {
            var ex = Assert.ThrowsAsync<EventException>(() => UpdateOneTimeEventAsync(hasWaitlist: true, (editDto, @event) =>
            {
                editDto.HasWaitlist = false;
                @event.EventParticipants.Add(new EventParticipant
                {
                    ApplicationUserId = "queued",
                    AttendStatus = (int)AttendingStatus.Waitlisted,
                    WaitlistedAt = DateTime.UtcNow
                });
            }));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventWaitlistCannotBeDisabledWithQueue));
        }

        private async Task<Guid> UpdateOneTimeEventAsync(bool hasWaitlist, Action<EditEventDto, Event> arrange = null)
        {
            MockPermissionService(_permissionService);
            var users = MockUsers();
            var eventTypes = MockEventTypes();
            MockEventOptions();
            var office = MockOffices().First();
            var eventId = Guid.NewGuid();
            var @event = MockOneTimeEvent(users, eventTypes, office, eventId, new List<EventReminder>());
            @event.HasWaitlist = hasWaitlist;

            var editDto = new EditEventDto
            {
                Id = @event.Id.ToString(),
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                ImageName = "imageUrl",
                Name = "Drinking event",
                Location = "New location",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                Offices = new EventOfficesDto
                {
                    OfficeNames = new[] { office.Name },
                    Value = "[\"" + office.Id + "\"]"
                },
                RegistrationDeadlineDate = @event.StartDate,
                MaxOptions = 0,
                HasWaitlist = hasWaitlist,
                ResponsibleUserId = users.First().Id,
                TypeId = eventTypes.Last().Id,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>(),
                UserId = users.First().Id,
                Reminders = new List<EventReminderDto>()
            };

            arrange?.Invoke(editDto, @event);

            await _eventService.UpdateEventAsync(editDto);

            return eventId;
        }

        private Event MockOneTimeEvent(List<ApplicationUser> users, List<EventType> eventTypes, Office office, Guid eventId, List<EventReminder> reminders)
        {
            var @event = new Event
            {
                Id = eventId,
                StartDate = DateTime.UtcNow.AddDays(4),
                EndDate = DateTime.UtcNow.AddDays(4),
                Created = DateTime.UtcNow,
                ResponsibleUserId = users.First().Id,
                EventRecurring = EventRecurrenceOptions.None,
                ImageName = "imageUrl",
                Name = "Drinking event",
                Place = "City",
                MaxParticipants = 15,
                OrganizationId = 1,
                Description = "desc",
                EventOptions = new List<EventOption>(),
                EventParticipants = new List<EventParticipant>(),
                Offices = $"[\"{office.Id}\"]",
                RegistrationDeadline = DateTime.UtcNow,
                MaxChoices = 1,
                ResponsibleUser = users.First(),
                EventType = eventTypes.Last(),
                EventTypeId = eventTypes.Last().Id,
                Reminders = reminders
            };
            _eventRemindersDbSet.SetDbSetDataForAsync(reminders);
            _eventsDbSet.SetDbSetDataForAsync(new[] { @event });
            return @event;
        }

        private Guid[] MockEventsListTest()
        {
            var guids = Enumerable.Repeat(0, 4).Select(_ => Guid.NewGuid()).ToArray();
            var participant1 = new EventParticipant
            {
                ApplicationUserId = "responsibleUserId",
                Created = DateTime.UtcNow.AddDays(-2),
                Id = 1,
                EventId = guids[0]
            };

            var participant2 = new EventParticipant
            {
                ApplicationUserId = "testUser1",
                Created = DateTime.UtcNow.AddDays(-2),
                Id = 2,
                EventId = guids[0]
            };

            var participant3 = new EventParticipant
            {
                ApplicationUserId = "testUser2",
                Created = DateTime.UtcNow.AddDays(-2),
                Id = 3,
                EventId = guids[1]
            };

            var events = new List<Event>
            {
                new Event
                {
                    Id = guids[0],
                    StartDate = DateTime.UtcNow.AddDays(4),
                    EndDate = DateTime.UtcNow.AddDays(4),
                    Created = DateTime.UtcNow,
                    EventTypeId = 1,
                    ResponsibleUserId = "responsibleUserId",
                    ImageName = "imageUrl",
                    Name = "Drinking event",
                    Place = "City",
                    MaxParticipants = 15,
                    OrganizationId = 2,
                    EventParticipants = new List<EventParticipant> { participant1, participant2 },
                    EventOptions = new List<EventOption>
                    {
                        new EventOption
                        {
                            Id = 1,
                            Option = "Notyetedited1"
                        },
                        new EventOption
                        {
                            Id = 2,
                            Option = "Notyetedited2"
                        }
                    },
                    Reminders = new List<EventReminder>()
                },
                new Event
                {
                    Id = guids[1],
                    StartDate = DateTime.UtcNow.AddDays(2),
                    EndDate = DateTime.UtcNow.AddDays(2),
                    Created = DateTime.UtcNow,
                    EventTypeId = 2,
                    ResponsibleUserId = "responsibleUserId",
                    ImageName = "imageUrl",
                    Name = "Drinking event",
                    Place = "City",
                    MaxParticipants = 15,
                    OrganizationId = 3,
                    EventParticipants = new List<EventParticipant> { participant3 },
                    EventOptions = new List<EventOption>(),
                    Reminders = new List<EventReminder>()
                },
                new Event
                {
                    Id = guids[2],
                    StartDate = DateTime.UtcNow.AddDays(3),
                    EndDate = DateTime.UtcNow.AddDays(3),
                    Created = DateTime.UtcNow,
                    EventTypeId = 3,
                    ResponsibleUserId = "responsibleUserId",
                    ImageName = "imageUrl",
                    Name = "Some event",
                    Place = "Some place",
                    MaxParticipants = 10,
                    OrganizationId = 2,
                    EventParticipants = new List<EventParticipant> { participant2 },
                    EventOptions = new List<EventOption>(),
                    Reminders = new List<EventReminder>()
                },
                new Event
                {
                    Id = guids[3],
                    StartDate = DateTime.UtcNow.AddDays(-3),
                    EndDate = DateTime.UtcNow.AddDays(-3),
                    Created = DateTime.UtcNow,
                    EventTypeId = 3,
                    ResponsibleUserId = "responsibleUserId2",
                    ImageName = "imageUrl",
                    Name = "Some event",
                    Place = "Some place",
                    MaxParticipants = 10,
                    OrganizationId = 2,
                    EventParticipants = new List<EventParticipant> { participant2 },
                    EventOptions = new List<EventOption>(),
                    Reminders = new List<EventReminder>()
                }
            };
            _eventsDbSet.SetDbSetDataForAsync(events.AsQueryable());
            return guids;
        }

        private void MockEventOptions()
        {
            var types = new List<EventOption>
            {
                new EventOption
                {
                    Id = 1,
                    Option = "test1"
                },
                new EventOption
                {
                    Id = 2,
                    Option = "test2"
                }
            };
            _eventOptionsDbSet.SetDbSetDataForAsync(types.AsQueryable());
        }

        private void MockPermissionService(IPermissionService permissionService)
        {
            permissionService.UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "1"), AdministrationPermissions.Event).Returns(true);
            permissionService.UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(x => x.UserId == "2"), AdministrationPermissions.Event).Returns(false);
        }

        private Guid MockEventDelete()
        {
            var reminders = new List<EventReminder>();
            var eventId = Guid.NewGuid();
            var events = new List<Event>
            {
                new Event
                {
                    Id = eventId,
                    Name = "event name",
                    Description = "event desc",
                    ImageName = "event image",
                    MaxParticipants = 10,
                    ResponsibleUserId = "eventHostId",
                    OrganizationId = 2,
                    Reminders = reminders
                }
            };

            _eventOptionsDbSet.SetDbSetDataForAsync(new List<EventOption>().AsQueryable());
            _eventRemindersDbSet.SetDbSetDataForAsync(reminders);
            _eventsDbSet.SetDbSetDataForAsync(events.AsQueryable());
            return eventId;
        }

        private Guid MockEventWithAllChildEntities()
        {
            var eventId = Guid.NewGuid();
            var responsibleUser1 = new ApplicationUser
            {
                Id = "responsibleUser1",
                FirstName = "user1f",
                LastName = "user1l",
                PictureId = "test picture"
            };

            var userParticipant1 = new ApplicationUser
            {
                Id = "userParticipant1",
                FirstName = "user3f",
                LastName = "user3l",
                PictureId = "test picture"
            };

            var userParticipant2 = new ApplicationUser
            {
                Id = "userParticipant2",
                FirstName = "user4f",
                LastName = "user4l",
                PictureId = "test picture"
            };

            var eventParticipants = new List<EventParticipant>
            {
                new EventParticipant
                {
                    Id = 1,
                    ApplicationUser = userParticipant1,
                    ApplicationUserId = "userParticipant1",
                    EventId = eventId
                },
                new EventParticipant
                {
                    Id = 2,
                    ApplicationUser = userParticipant2,
                    ApplicationUserId = "userParticipant2",
                    EventId = eventId
                }
            };

            var eventOptions = new List<EventOption>
            {
                new EventOption
                {
                    Id = 1,
                    Option = "Option1",
                    EventParticipants = eventParticipants
                },
                new EventOption
                {
                    Id = 2,
                    Option = "Option2",
                    EventParticipants = new List<EventParticipant>()
                }
            };

            var eventTypes = new List<EventType>
            {
                new EventType
                {
                    Id = 1,
                    Name = "type1",
                    OrganizationId = 2
                },
                new EventType
                {
                    Id = 2,
                    Name = "type2",
                    OrganizationId = 2
                },
                new EventType
                {
                    Id = 3,
                    Name = "type3",
                    OrganizationId = 2
                }
            };

            var events = new List<Event>
            {
                new Event
                {
                    Id = eventId,
                    Description = "desc",
                    EventOptions = eventOptions,
                    EventParticipants = eventParticipants,
                    EventQuestions = new List<EventQuestion>(),
                    Offices = "[\"1\"]",
                    StartDate = DateTime.UtcNow,
                    EndDate = DateTime.UtcNow,
                    RegistrationDeadline = DateTime.UtcNow,
                    MaxChoices = 1,
                    MaxParticipants = 3,
                    Name = "name",
                    OrganizationId = 2,
                    ResponsibleUser = responsibleUser1,
                    ResponsibleUserId = responsibleUser1.Id,
                    ImageName = "image",
                    Place = "place",
                    EventType = eventTypes.Last(),
                    EventTypeId = 3,
                    Reminders = new List<EventReminder>()
                }
            };

            _eventsDbSet.SetDbSetDataForAsync(events.AsQueryable());

            MockOffices();

            return eventId;
        }

        private List<Office> MockOffices()
        {
            var offices = new List<Office>
            {
                new Office
                {
                    Id = 1,
                    Address = new Address { City = "Vilnius", Building = "Ofisas", Country = "Lithuania", Street = "Lvovo" },
                    Name = "office1",
                    OrganizationId = 1
                }
            };

            _officeDbSet.SetDbSetDataForAsync(offices.AsQueryable());
            return offices;
        }
    }
}
