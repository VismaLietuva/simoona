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

        [TestCase(BusinessLayerConstants.AdditionalHardwareServiceCategory, true)]
        [TestCase("Office Supplies", false)]
        public async Task NotifyAboutNewServiceRequestAsync_EmailsTheRequestersCoachOnlyForAdditionalHardware(string categoryName, bool coachIsEmailed)
        {
            var category = new List<ServiceRequestCategory> { new ServiceRequestCategory { Name = categoryName } };
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(new List<Organization> { new Organization { Id = OrganizationId, ShortName = OrganizationShortName, Name = "Org" } });
            uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "requester", Email = "requester@example.com", ManagerId = "coach", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() },
                new ApplicationUser { Id = "coach", Email = "coach@example.com", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() },
                new ApplicationUser { Id = "assignee", Email = "assignee@example.com", ServiceRequestCategoriesAssigned = category },
                new ApplicationUser { Id = "colleague", Email = "colleague@example.com", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() }
            });
            uow.MockDbSetForAsync(new List<ApplicationRole>());
            uow.MockDbSetForAsync(new List<IdentityUserRole<string>>());
            uow.MockDbSetForAsync(new List<ServiceRequestStatus>());
            uow.MockDbSetForAsync(new List<ServiceRequest> { new ServiceRequest { Id = 7, OrganizationId = OrganizationId, EmployeeId = "requester", Title = "Docking station", CategoryName = categoryName } });
            var mailingService = Substitute.For<IMailingService>();
            var sut = new ServiceRequestNotificationService(
                uow,
                mailingService,
                Substitute.For<IMailTemplate>(),
                Substitute.For<IApplicationSettings>(),
                Substitute.For<IEmailMarkdownRenderer>());

            await sut.NotifyAboutNewServiceRequestAsync(new CreatedServiceRequestDto { ServiceRequestId = 7 });

            var expected = coachIsEmailed
                ? new[] { "coach@example.com", "assignee@example.com" }
                : new[] { "assignee@example.com" };
            await mailingService.Received(1).SendEmailAsync(Arg.Is<EmailDto>(email => email.Receivers.SequenceEqual(expected)));
        }

        [Test]
        public async Task NotifyAboutCoachDecisionAsync_EmailsTheRequesterAndAssigneesButNotTheCoach()
        {
            var category = new List<ServiceRequestCategory> { new ServiceRequestCategory { Name = BusinessLayerConstants.AdditionalHardwareServiceCategory } };
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(new List<Organization> { new Organization { Id = OrganizationId, ShortName = OrganizationShortName, Name = "Org" } });
            uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "requester", Email = "requester@example.com", FirstName = "Tomas", LastName = "Kazlauskas", ManagerId = "coach", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() },
                new ApplicationUser { Id = "coach", Email = "coach@example.com", FirstName = "Rasa", LastName = "Petraitiene", ServiceRequestCategoriesAssigned = category },
                new ApplicationUser { Id = "assignee", Email = "assignee@example.com", ServiceRequestCategoriesAssigned = category },
                new ApplicationUser { Id = "colleague", Email = "colleague@example.com", ServiceRequestCategoriesAssigned = new List<ServiceRequestCategory>() }
            });
            uow.MockDbSetForAsync(new List<ApplicationRole>());
            uow.MockDbSetForAsync(new List<IdentityUserRole<string>>());
            uow.MockDbSetForAsync(new List<ServiceRequestStatus>());
            uow.MockDbSetForAsync(new List<ServiceRequest> { new ServiceRequest { Id = 7, OrganizationId = OrganizationId, EmployeeId = "requester", Title = "Second monitor", CategoryName = BusinessLayerConstants.AdditionalHardwareServiceCategory } });
            var mailingService = Substitute.For<IMailingService>();
            var mailTemplate = Substitute.For<IMailTemplate>();
            var sut = new ServiceRequestNotificationService(
                uow,
                mailingService,
                mailTemplate,
                Substitute.For<IApplicationSettings>(),
                Substitute.For<IEmailMarkdownRenderer>());

            await sut.NotifyAboutCoachDecisionAsync(7, ServiceRequestCoachDecision.Rejected, "coach");

            await mailingService.Received(1).SendEmailAsync(Arg.Is<EmailDto>(email =>
                email.Receivers.SequenceEqual(new[] { "requester@example.com", "assignee@example.com" }) &&
                email.Subject == "Rasa Petraitiene has rejected Tomas Kazlauskas's request"));
            await mailTemplate.Received(1).GenerateAsync(
                Arg.Is<ServiceRequestCoachDecisionEmailTemplateViewModel>(model =>
                    model.FullName == "Rasa Petraitiene" &&
                    model.RequesterFullName == "Tomas Kazlauskas" &&
                    model.Decision == "rejected" &&
                    model.ServiceRequestTitle == "Second monitor"),
                EmailPremiumTemplateCacheKeys.ServiceRequestCoachDecision);
        }
    }
}
