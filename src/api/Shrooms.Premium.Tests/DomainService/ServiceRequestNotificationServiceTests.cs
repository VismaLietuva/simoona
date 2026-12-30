using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Email;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using Shrooms.Premium.Domain.Services.Email.ServiceRequest;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService
{
    [TestFixture]
    public class ServiceRequestNotificationServiceTests
    {
        private const int OrganizationId = 3;
        private const string OrganizationShortName = "org";
        private const string Markdown = "**On** the way";
        private const string Html = "<p><strong>On</strong> the way</p>";

        private IMailingService _mailingService;
        private IMailTemplate _mailTemplate;

        [Test]
        public async Task NotifyAboutNewCommentAsync_RendersCommentAsMarkdown()
        {
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(new List<Organization> { new Organization { Id = OrganizationId, ShortName = OrganizationShortName, Name = "Org" } });
            uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "requester", Email = "requester@example.com", FirstName = "Tomas", LastName = "Kazlauskas" },
                new ApplicationUser { Id = "commenter", Email = "commenter@example.com", FirstName = "Rasa", LastName = "Petraitiene" }
            });
            uow.MockDbSetForAsync(new List<ApplicationRole> { new ApplicationRole { Id = "role", Name = Roles.ServiceRequestNotification } });
            uow.MockDbSetForAsync(new List<IdentityUserRole<string>>());
            uow.MockDbSetForAsync(new List<ServiceRequestStatus>());
            uow.MockDbSetForAsync(new List<ServiceRequest> { new ServiceRequest { Id = 7, OrganizationId = OrganizationId, EmployeeId = "requester", Title = "Broken monitor" } });
            var mailTemplate = Substitute.For<IMailTemplate>();
            var emailMarkdownRenderer = Substitute.For<IEmailMarkdownRenderer>();
            emailMarkdownRenderer.RenderAsync(Markdown, OrganizationId, OrganizationShortName).Returns(Html);
            var sut = new ServiceRequestNotificationService(
                uow,
                Substitute.For<IMailingService>(),
                mailTemplate,
                Substitute.For<IApplicationSettings>(),
                emailMarkdownRenderer);

            await sut.NotifyAboutNewCommentAsync(new ServiceRequestCreatedCommentDto
            {
                ServiceRequestId = 7,
                CommentedEmployeeId = "commenter",
                CommentContent = Markdown
            });

            await mailTemplate.Received(1).GenerateAsync(
                Arg.Is<ServiceRequestCommentEmailTemplateViewModel>(model => model.Comment == Html),
                EmailPremiumTemplateCacheKeys.ServiceRequestComment);
        }

        [Test]
        [SetCulture("en-US")]
        public async Task NotifyAboutNewServiceRequestAsync_RequestAwaitsTheCoach_AsksTheCoachAndTellsAssigneesWhoApproves()
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory);

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            Assert.That(SentEmails(), Is.EqualTo(new[]
            {
                "assignee@example.com: New service request",
                "coach@example.com: Tomas Kazlauskas's request needs your approval"
            }));
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<NewServiceRequestEmailTemplateViewModel>(model => !model.IsForCoach && model.CoachFullName == "Rasa Petraitiene" && model.FullName == "Tomas Kazlauskas"),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<NewServiceRequestEmailTemplateViewModel>(model => model.IsForCoach && model.FullName == "Tomas Kazlauskas"),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
        }

        [Test]
        [SetCulture("en-US")]
        public async Task NotifyAboutNewServiceRequestAsync_CoachIsAlsoAnAssignee_GetsOnlyTheCoachEmail()
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory, coachIsAssignee: true);

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            Assert.That(SentEmails(), Is.EqualTo(new[]
            {
                "assignee@example.com: New service request",
                "coach@example.com: Tomas Kazlauskas's request needs your approval"
            }));
        }

        [TestCase("Office Supplies", "coach")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, null)]
        [SetCulture("en-US")]
        public async Task NotifyAboutNewServiceRequestAsync_RequestDoesNotAwaitACoach_EmailsAssigneesAsBefore(string categoryName, string requestersCoachId)
        {
            var sut = ServiceWith(categoryName, requestersCoachId);

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            Assert.That(SentEmails(), Is.EqualTo(new[] { "assignee@example.com: New service request" }));
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<NewServiceRequestEmailTemplateViewModel>(model => !model.IsForCoach && model.CoachFullName == null),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
        }

        [Test]
        [SetCulture("en-US")]
        public async Task NotifyAboutNewServiceRequestAsync_RequestersCoachIsDeleted_EmailsAssigneesAsBefore()
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory, coachIsDeleted: true);

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            Assert.That(SentEmails(), Is.EqualTo(new[] { "assignee@example.com: New service request" }));
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<NewServiceRequestEmailTemplateViewModel>(model => !model.IsForCoach && model.CoachFullName == null),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
        }

        [Test]
        [SetCulture("lt-LT")]
        public async Task NotifyAboutNewServiceRequestAsync_LithuanianCulture_TranslatesBothSubjects()
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory);

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            Assert.That(SentEmails(), Is.EqualTo(new[]
            {
                "assignee@example.com: Naujas užsakymas",
                "coach@example.com: Tomas Kazlauskas pateikė užsakymą, laukiantį Jūsų patvirtinimo"
            }));
        }

        [TestCase(false)]
        [TestCase(true)]
        [SetCulture("en-US")]
        public async Task NotifyCoachAboutReopenedServiceRequestAsync_AsksOnlyTheCoach(bool coachIsAssignee)
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory, coachIsAssignee: coachIsAssignee);

            await sut.NotifyCoachAboutReopenedServiceRequestAsync(7, "admin");

            Assert.That(SentEmails(), Is.EqualTo(new[] { "coach@example.com: Tomas Kazlauskas's request needs your approval" }));
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<NewServiceRequestEmailTemplateViewModel>(model => model.IsForCoach && model.FullName == "Tomas Kazlauskas" && model.CoachFullName == "Rasa Petraitiene"),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
        }

        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "coach", false, "coach")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "coach", true, "admin")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, "requester", false, "admin")]
        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, null, false, "admin")]
        [TestCase("Office Supplies", "coach", false, "admin")]
        public async Task NotifyCoachAboutReopenedServiceRequestAsync_NoOtherCoachToAsk_SendsNothing(string categoryName, string requestersCoachId, bool coachIsDeleted, string reopenedById)
        {
            var sut = ServiceWith(categoryName, requestersCoachId, coachIsDeleted: coachIsDeleted);

            await sut.NotifyCoachAboutReopenedServiceRequestAsync(7, reopenedById);

            Assert.That(SentEmails(), Is.Empty);
        }

        [TestCase(ServiceRequestCoachDecision.Approved, "Rasa Petraitiene has approved Tomas Kazlauskas's request", "approved", false)]
        [TestCase(ServiceRequestCoachDecision.Rejected, "Rasa Petraitiene has rejected Tomas Kazlauskas's request", "rejected", true)]
        public async Task NotifyAboutCoachDecisionAsync_EmailsTheRequesterAndAssigneesButNotTheCoach(ServiceRequestCoachDecision decision, string subject, string decisionText, bool isRejected)
        {
            var sut = ServiceWith(BusinessLayerConstants.AdditionalHardwareServiceCategory, coachIsAssignee: true);

            await sut.NotifyAboutCoachDecisionAsync(7, decision, "coach");

            Assert.That(SentEmails(), Is.EqualTo(new[] { $"requester@example.com, assignee@example.com: {subject}" }));
            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<ServiceRequestCoachDecisionEmailTemplateViewModel>(model =>
                    model.FullName == "Rasa Petraitiene" &&
                    model.RequesterFullName == "Tomas Kazlauskas" &&
                    model.Decision == decisionText &&
                    model.IsRejected == isRejected &&
                    model.ServiceRequestTitle == "Second monitor"),
                EmailPremiumTemplateCacheKeys.ServiceRequestCoachDecision);
        }

        private ServiceRequestNotificationService ServiceWith(string categoryName, string requestersCoachId = "coach", bool coachIsAssignee = false, bool coachIsDeleted = false)
        {
            var category = new List<ServiceRequestCategory> { new ServiceRequestCategory { Name = categoryName } };
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(new List<Organization> { new Organization { Id = OrganizationId, ShortName = OrganizationShortName, Name = "Org" } });
            uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "requester", Email = "requester@example.com", FirstName = "Tomas", LastName = "Kazlauskas", ManagerId = requestersCoachId, ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() },
                new ApplicationUser { Id = "coach", Email = "coach@example.com", FirstName = "Rasa", LastName = "Petraitiene", ServiceRequestCategoriesAssigned = coachIsAssignee ? category : new List<ServiceRequestCategory>() },
                new ApplicationUser { Id = "assignee", Email = "assignee@example.com", ServiceRequestCategoriesAssigned = category },
                new ApplicationUser { Id = "colleague", Email = "colleague@example.com", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() }
            }.Where(user => !(coachIsDeleted && user.Id == "coach")).ToList());
            uow.MockDbSetForAsync(new List<ApplicationRole>());
            uow.MockDbSetForAsync(new List<IdentityUserRole<string>>());
            uow.MockDbSetForAsync(new List<ServiceRequestStatus>());
            uow.MockDbSetForAsync(new List<ServiceRequest> { new ServiceRequest { Id = 7, OrganizationId = OrganizationId, EmployeeId = "requester", Title = "Second monitor", CategoryName = categoryName } });
            _mailingService = Substitute.For<IMailingService>();
            _mailTemplate = Substitute.For<IMailTemplate>();

            return new ServiceRequestNotificationService(
                uow,
                _mailingService,
                _mailTemplate,
                Substitute.For<IApplicationSettings>(),
                Substitute.For<IEmailMarkdownRenderer>());
        }

        private List<string> SentEmails()
        {
            return _mailingService.ReceivedCalls()
                .Where(call => call.GetMethodInfo().Name == nameof(IMailingService.SendEmailAsync))
                .Select(call => (EmailDto)call.GetArguments()[0])
                .Select(email => $"{string.Join(", ", email.Receivers)}: {email.Subject}")
                .ToList();
        }
    }
}
