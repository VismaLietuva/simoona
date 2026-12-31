using System;
using System.Collections.Generic;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.DataTransferObjects.Models.Lotteries;

namespace Shrooms.EmailTemplates.Seeds
{
    // Sample view models for every template. Must stay deterministic - no DateTime.Now.
    public static class EmailTemplateSeeds
    {
        public const string ShowcaseKey = "/EmailTemplates/Design/Showcase.cshtml";

        private const string SettingsUrl = "https://simoona.example.com/settings/notifications";
        private const string HomeUrl = "https://simoona.example.com/";
        private const string PictureUrl = "https://simoona.example.com/pictures/avatar.png";
        private static readonly DateTime SampleDate = new DateTime(2026, 3, 17, 9, 30, 0, DateTimeKind.Utc);
        private static readonly DateTime SampleEndDate = new DateTime(2026, 3, 17, 17, 0, 0, DateTimeKind.Utc);

        public static IReadOnlyList<EmailTemplateSeed> All { get; } = BuildAll();

        public static IReadOnlyList<EmailTemplateSeed> Variants { get; } = new List<EmailTemplateSeed>
        {
            new(EmailPremiumTemplateCacheKeys.ServiceRequest, new NewServiceRequestEmailTemplateViewModel(
                SettingsUrl, "Second monitor", "Tomas Kazlauskas",
                "https://simoona.example.com/service-requests/1", "Rasa Petraitiene", false), "Assignee"),
            new(EmailPremiumTemplateCacheKeys.ServiceRequest, new NewServiceRequestEmailTemplateViewModel(
                SettingsUrl, "Second monitor", "Tomas Kazlauskas",
                "https://simoona.example.com/service-requests/1", "Rasa Petraitiene", true), "Coach"),
            new(EmailPremiumTemplateCacheKeys.ServiceRequestCoachDecision, new ServiceRequestCoachDecisionEmailTemplateViewModel(
                SettingsUrl, "Second monitor", "Rasa Petraitiene", "Tomas Kazlauskas", "rejected", true,
                "https://simoona.example.com/service-requests/1"), "Rejected")
        };

        private static IReadOnlyList<EmailTemplateSeed> BuildAll()
        {
            var seeds = new List<EmailTemplateSeed>
            {
                // Core
                new(EmailTemplateCacheKeys.NewWallPost, new NewWallPostEmailTemplateViewModel(
                    "New post in Engineering wall", "Engineering wall", "Wall", PictureUrl, "Rasa Petraitiene", "https://simoona.example.com/posts/1",
                    "We are shipping the new email templates this week 🎉 <img src=\"https://simoona.example.com/storage/org/parrot.gif\" alt=\":parrot:\" title=\":parrot:\" width=\"20\" height=\"20\" style=\"vertical-align:-4px\">", SettingsUrl, "Read it")),
                new(EmailTemplateCacheKeys.NewPostComment, new NewCommentEmailTemplateViewModel(
                    "New comment in Engineering wall", "Engineering wall", "Wall", PictureUrl, "Rasa Petraitiene", "https://simoona.example.com/posts/1#c2",
                    "Agreed - let us pick this up on Monday.", SettingsUrl, "View comment")),
                new(EmailTemplateCacheKeys.NewMention, new NewMentionTemplateViewModel(
                    "You were mentioned", "Tomas Kazlauskas", "Rasa Petraitiene",
                    "https://simoona.example.com/posts/1", SettingsUrl,
                    "@Tomas Kazlauskas could you review this before the release?")),
                new(EmailTemplateCacheKeys.BirthdaysNotification, new BirthdaysNotificationTemplateViewModel(
                    new List<BirthdaysNotificationEmployeeViewModel>
                    {
                        new() { FullName = "Rasa Petraitiene", PictureUrl = PictureUrl, ProfileUrl = "https://simoona.example.com/profile/1" },
                        new() { FullName = "Tomas Kazlauskas", PictureUrl = PictureUrl, ProfileUrl = "https://simoona.example.com/profile/2" }
                    },
                    SettingsUrl)),
                new(EmailTemplateCacheKeys.KudosSent, new KudosSentEmailTemplateViewModel(
                    SettingsUrl, "Rasa Petraitiene", 25.00m, "<p>Thanks for covering the <strong>on-call</strong> shift.</p>",
                    "https://simoona.example.com/kudos/profile/1")),
                new(EmailTemplateCacheKeys.KudosReceived, new KudosReceivedDecreasedEmailTemplateViewModel(
                    SettingsUrl, 25.00m, "Send a Smile", "Rasa Petraitiene", "<p>Thanks for covering the <strong>on-call</strong> shift.</p>",
                    "https://simoona.example.com/kudos/profile/1")),
                new(EmailTemplateCacheKeys.KudosDecreased, new KudosReceivedDecreasedEmailTemplateViewModel(
                    SettingsUrl, 15.00m, "Minus Kudos", "Rasa Petraitiene", "<p>Correcting a duplicate award.</p>",
                    "https://simoona.example.com/kudos/profile/1")),
                new(EmailTemplateCacheKeys.KudosRejected, new KudosRejectedEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", 25.00m, "Send a Smile", "<p>Thanks for covering the <strong>on-call</strong> shift.</p>",
                    "Kudos type does not match the described work.", "https://simoona.example.com/kudos/profile/1")),
                new(EmailTemplateCacheKeys.UserConfirmation, new UserConfirmationEmailTemplateViewModel(
                    SettingsUrl, "https://simoona.example.com",
                    "<p>Welcome to Simoona. Your account is ready.</p>")),
                new(EmailTemplateCacheKeys.NotificationAboutNewUser, new NotificationAboutNewUserEmailTemplateViewModel(
                    SettingsUrl, "https://simoona.example.com/profile/3", "Tomas Kazlauskas")),
                new(EmailTemplateCacheKeys.ResetPassword, new ResetPasswordTemplateViewModel(
                    "Tomas Kazlauskas", SettingsUrl, "https://simoona.example.com/reset?token=sample")),
                new(EmailTemplateCacheKeys.VerifyEmail, new VerifyEmailTemplateViewModel(
                    "Tomas Kazlauskas", SettingsUrl, "https://simoona.example.com/verify?token=sample")),

                // Premium
                new(EmailPremiumTemplateCacheKeys.BookTaken, new BookTakenEmailTemplateViewModel(
                    SettingsUrl, "Refactoring", "Martin Fowler", "https://simoona.example.com/books/1")),
                new(EmailPremiumTemplateCacheKeys.BookRemind, new BookReminderEmailTemplateViewModel(
                    "Refactoring", "Martin Fowler", "2026-03-01", "https://simoona.example.com/books/1",
                    "Tomas Kazlauskas", SettingsUrl)),
                new(EmailPremiumTemplateCacheKeys.BookReport, new BookReportEmailTemplateViewModel(
                    "Refactoring", "Martin Fowler", "Book is missing", "Last seen in the Vilnius office.",
                    "https://simoona.example.com/books/1", "Tomas Kazlauskas", SettingsUrl)),
                new(EmailPremiumTemplateCacheKeys.CommitteeSuggestion, new CommitteeSuggestionEmailTemplateViewModel(
                    SettingsUrl, "Culture committee", "Quarterly team lunch",
                    "Rotating the venue each quarter so every team gets a turn.",
                    "https://simoona.example.com/committees/1")),
                new(EmailPremiumTemplateCacheKeys.EventNew, new NewEventEmailTemplateViewModel(
                    "https://simoona.example.com/events/1", "Engineering Q&A",
                    "<p>Roadmap review followed by open questions.</p>", "Vilnius HQ, 4th floor",
                    SampleDate, SettingsUrl)),
                new(EmailPremiumTemplateCacheKeys.EventShared, new SharedEventEmailTemplateViewModel(
                    "https://simoona.example.com/posts/9", "https://simoona.example.com/events/1",
                    "Rasa Petraitiene", "<p>Worth attending if you work on the API.</p>", "Sales & Ops wall",
                    "Engineering Q&A", SampleDate, "<p>Roadmap review followed by open questions.</p>",
                    "Vilnius HQ, 4th floor", SettingsUrl)),
                new(EmailPremiumTemplateCacheKeys.EventStartRemind, new EventReminderStartEmailTemplateViewModel(
                    SettingsUrl, "Engineering all-hands", "https://simoona.example.com/events/1", SampleDate)),
                new(EmailPremiumTemplateCacheKeys.EventDeadlineRemind, new EventReminderDeadlineEmailTemplateViewModel(
                    SettingsUrl, "Engineering all-hands", "https://simoona.example.com/events/1",
                    SampleDate, SampleEndDate)),
                new(EmailPremiumTemplateCacheKeys.EventParticipantExpelled, new EventParticipantExpelledEmailTemplateViewModel(
                    SettingsUrl, "Engineering all-hands", "https://simoona.example.com/events/1")),
                new(EmailPremiumTemplateCacheKeys.EventCancelled, new EventCancelledEmailTemplateViewModel(
                    SettingsUrl, "Engineering all-hands", "https://simoona.example.com/events/1",
                    "The venue is closed for renovation.")),
                new(EmailPremiumTemplateCacheKeys.EventJoinRemind,new EventJoinRemindEmailTemplateViewModel(SettingsUrl)
                {
                    EventTypes = new Dictionary<string, string>
                    {
                        { "Team building", "https://simoona.example.com/events?type=team-building" },
                        { "Workshops", "https://simoona.example.com/events?type=workshops" }
                    }
                }),
                new(EmailPremiumTemplateCacheKeys.CoacheeJoinedEvent, new CoacheeJoinedEventEmailTemplateViewModel(
                    SettingsUrl, SampleAttendStatus(), "https://simoona.example.com/events/1")),
                new(EmailPremiumTemplateCacheKeys.CoacheeLeftEvent, new CoacheeLeftEventEmailTemplateViewModel(
                    SettingsUrl, SampleAttendStatus(), "https://simoona.example.com/events/1")),
                new(EmailPremiumTemplateCacheKeys.LoyaltyKudosReceived, new LoyaltyKudosReceivedDecreasedEmailTemplateViewModel(
                    SettingsUrl, 50.00m, "Loyalty Kudos", "Simoona", "<p>Two years with the <strong>company</strong>.</p>",
                    "https://simoona.example.com/kudos/profile/1")),
                new(EmailPremiumTemplateCacheKeys.LoyaltyKudosDecreased, new LoyaltyKudosReceivedDecreasedEmailTemplateViewModel(
                    SettingsUrl, 20.00m, "Loyalty Kudos", "Simoona", "<p>Correcting a duplicate award.</p>",
                    "https://simoona.example.com/kudos/profile/1")),
                new(EmailPremiumTemplateCacheKeys.ServiceRequest, new NewServiceRequestEmailTemplateViewModel(
                    SettingsUrl, "Broken monitor at desk 14", "Tomas Kazlauskas",
                    "https://simoona.example.com/service-requests/1", null, false)),
                new(EmailPremiumTemplateCacheKeys.ServiceRequestComment, new ServiceRequestCommentEmailTemplateViewModel(
                    SettingsUrl, "Broken monitor at desk 14", "Rasa Petraitiene",
                    "<p>A <strong>replacement</strong> is on the way.</p>", "https://simoona.example.com/service-requests/1")),
                new(EmailPremiumTemplateCacheKeys.ServiceRequestUpdate, new ServiceRequestUpdateEmailTemplateViewModel(
                    SettingsUrl, "Broken monitor at desk 14", "Rasa Petraitiene", "Done",
                    "https://simoona.example.com/service-requests/1")),
                new(EmailPremiumTemplateCacheKeys.ServiceRequestCoachDecision, new ServiceRequestCoachDecisionEmailTemplateViewModel(
                    SettingsUrl, "Second monitor", "Rasa Petraitiene", "Tomas Kazlauskas", "approved", false,
                    "https://simoona.example.com/service-requests/1")),
                new(EmailPremiumTemplateCacheKeys.StartedLottery, new StartedLotteryEmailTemplateViewModel(
                    new LotteryStartedEmailDto
                    {
                        Id = 1,
                        Title = "Concert tickets",
                        Description = "Two tickets to the summer festival.",
                        EntryFee = 20,
                        EndDate = SampleEndDate
                    },
                    "https://simoona.example.com/lotteries/1", SampleEndDate, SettingsUrl)),
                new(EmailPremiumTemplateCacheKeys.LotteryTicketGifted, new LotteryTicketGiftedEmailTemplateViewModel(
                    "Concert tickets", "https://simoona.example.com/lotteries/1", "Rasa Petraitiene", 3, SettingsUrl)),

                // Vacations
                new(EmailPremiumTemplateCacheKeys.VacationSubmitted, new VacationSubmittedEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-20", "Annual leave", "4",
                    "https://simoona.example.com/vacations/manage",
                    "https://simoona.example.com/vacations/approve/1",
                    "https://simoona.example.com/vacations/reject/1")
                    { Note = "Taking the children skiing.", ActorName = "Tomas Kazlauskas" }),
                new(EmailPremiumTemplateCacheKeys.VacationChanged, new VacationSubmittedEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-18 – 2026-03-20", "Annual leave", "3",
                    "https://simoona.example.com/vacations/manage",
                    "https://simoona.example.com/vacations/approve/1",
                    "https://simoona.example.com/vacations/reject/1")
                    { Note = "One day shorter than before.", ActorName = "Tomas Kazlauskas" }),
                new(EmailPremiumTemplateCacheKeys.VacationWithdrawn, new VacationEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-20", "Annual leave", "4",
                    "https://simoona.example.com/vacations/manage")
                    { ActorName = "Tomas Kazlauskas" }),
                new(EmailPremiumTemplateCacheKeys.VacationDecided, new VacationEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-20", "Annual leave", "4",
                    "https://simoona.example.com/vacations")
                    { Outcome = "approved", ActorName = "Rasa Petraitiene" }),
                new(EmailPremiumTemplateCacheKeys.VacationDecidedByAdmin, new VacationEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-20", "Annual leave", "4",
                    "https://simoona.example.com/vacations/manage")
                    { Outcome = "rejected", Note = "The team is short that week.", ActorName = "Rasa Petraitiene" }),

                // Time registration
                new(EmailPremiumTemplateCacheKeys.OvertimeRequested, new OvertimeDecidableEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-18", "2",
                    "The release needs final testing before Thursday.",
                    "https://simoona.example.com/time-registration/manage",
                    "https://simoona.example.com/overtime/approve/1",
                    "https://simoona.example.com/overtime/reject/1")
                    { ActorName = "Tomas Kazlauskas" }),
                new(EmailPremiumTemplateCacheKeys.OvertimeOrdered, new OvertimeDecidableEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-21", "4",
                    "Production incident follow-up.",
                    "https://simoona.example.com/time-registration",
                    "https://simoona.example.com/overtime/approve/2",
                    "https://simoona.example.com/overtime/reject/2")
                    { ActorName = "Rasa Petraitiene" }),
                new(EmailPremiumTemplateCacheKeys.OvertimeDecided, new OvertimeEmailTemplateViewModel(
                    SettingsUrl, "Tomas Kazlauskas", "2026-03-17 – 2026-03-18", "2",
                    "The release needs final testing before Thursday.",
                    "https://simoona.example.com/time-registration")
                    { Outcome = "rejected", Note = "Please plan it for the next sprint.", ActorName = "Rasa Petraitiene" }),
                new(EmailPremiumTemplateCacheKeys.TimeSubmitReminder, new TimeSubmitReminderEmailTemplateViewModel(
                    SettingsUrl, "March 2026", "https://simoona.example.com/time-registration")),
                new(EmailPremiumTemplateCacheKeys.TimeApproveReminder, new TimeApproveReminderEmailTemplateViewModel(
                    SettingsUrl, "March 2026", "Tomas Kazlauskas, Rasa Petraitiene", "Jonas Jonaitis",
                    "https://simoona.example.com/time-registration/manage")),

                new(ShowcaseKey, new KudosSentEmailTemplateViewModel(SettingsUrl, "Rasa Petraitiene", 25, "Sample", "https://simoona.example.com"))
            };

            // MailTemplate fills this from configuration; renders that bypass it need it too.
            seeds.ForEach(seed => seed.Model.HomeUrl = HomeUrl);

            return seeds;
        }

        private static UserEventAttendStatusChangeEmailDto SampleAttendStatus()
        {
            return new UserEventAttendStatusChangeEmailDto
            {
                FirstName = "Tomas",
                LastName = "Kazlauskas",
                OrganizationId = 1,
                ManagerId = "manager-1",
                ManagerEmail = "manager@simoona.example.com",
                EventName = "Engineering all-hands",
                EventId = new Guid("00000000-0000-0000-0000-000000000001"),
                EventStartDate = SampleDate,
                EventEndDate = SampleEndDate
            };
        }
    }

    public record EmailTemplateSeed(string Key, BaseEmailTemplateViewModel Model, string Variant = null);
}
