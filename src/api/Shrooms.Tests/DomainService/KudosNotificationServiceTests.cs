using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Email.Kudos;
using Shrooms.Tests.Extensions;
using System.Linq;
using Shrooms.Domain.Services.Permissions;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class KudosNotificationServiceTests
    {
        private const int OrganizationId = 3;
        private const string OrganizationShortName = "org";
        private const string Markdown = "**Great**";
        private const string Html = "<p><strong>Great</strong></p>";

        private IMailTemplate _mailTemplate;
        private IEmailMarkdownRenderer _emailMarkdownRenderer;
        private IMailingService _mailingService;
        private IPermissionService _permissionService;
        private KudosNotificationService _sut;

        [SetUp]
        public void SetUp()
        {
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(new List<Organization> { new Organization { Id = OrganizationId, ShortName = OrganizationShortName } });
            uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = "sender", FirstName = "Jane", LastName = "Doe", Email = "sender@example.com" },
                new ApplicationUser { Id = "receiver", FirstName = "Ada", LastName = "Lovelace", Email = "receiver@example.com" },
                new ApplicationUser { Id = "receiver2", Email = "receiver2@example.com" },
                new ApplicationUser { Id = "no-email" }
            });

            _mailTemplate = Substitute.For<IMailTemplate>();
            _emailMarkdownRenderer = Substitute.For<IEmailMarkdownRenderer>();
            _emailMarkdownRenderer.RenderAsync(Markdown, OrganizationId, OrganizationShortName).Returns(Html);

            _permissionService = Substitute.For<IPermissionService>();
            _permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
                .Returns(call => Task.FromResult<IList<string>>(call.Arg<IEnumerable<string>>().ToList()));

            _mailTemplate.GenerateAsync(Arg.Any<KudosSentEmailTemplateViewModel>(), EmailTemplateCacheKeys.KudosSent)
                .Returns(call =>
                {
                    var model = call.Arg<KudosSentEmailTemplateViewModel>();
                    return $"{model.KudosSenderName}|{model.KudosAmount}|{model.Comment}|{model.KudosProfileUrl}";
                });

            var appSettings = Substitute.For<IApplicationSettings>();
            appSettings.KudosProfileUrl(OrganizationShortName, Arg.Any<string>()).Returns(call => "profile/" + call.ArgAt<string>(1));
            _mailingService = Substitute.For<IMailingService>();

            _sut = new KudosNotificationService(
                uow,
                _mailingService,
                appSettings,
                _mailTemplate,
                _emailMarkdownRenderer,
                _permissionService);
        }

        [Test]
        public async Task NotifyApprovedKudosRecipientAsync_RendersCommentAsMarkdown()
        {
            await _sut.NotifyApprovedKudosRecipientAsync(KudosLog());

            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<KudosReceivedDecreasedEmailTemplateViewModel>(model => model.Comment == Html),
                EmailTemplateCacheKeys.KudosReceived);
        }

        [Test]
        public async Task NotifyApprovedKudosDecreaseRecipientAsync_RendersCommentAsMarkdown()
        {
            await _sut.NotifyApprovedKudosDecreaseRecipientAsync(KudosLog());

            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<KudosReceivedDecreasedEmailTemplateViewModel>(model => model.Comment == Html),
                EmailTemplateCacheKeys.KudosDecreased);
        }

        [Test]
        public async Task NotifyRejectedKudosLogSenderAsync_RendersCommentAsMarkdown()
        {
            await _sut.NotifyRejectedKudosLogSenderAsync(KudosLog());

            await _mailTemplate.Received(1).GenerateAsync(
                Arg.Is<KudosRejectedEmailTemplateViewModel>(model => model.Comment == Html),
                EmailTemplateCacheKeys.KudosRejected);
        }

        [Test]
        public async Task NotifyAboutKudosSentAsync_SendsEveryReceiverTheirOwnEmail()
        {
            await _sut.NotifyAboutKudosSentAsync(KudosSent("receiver", "receiver2"));

            var emails = SentEmails();
            Assert.Multiple(() =>
            {
                Assert.That(emails.Select(email => email.Receivers), Is.EquivalentTo(new[] { new[] { "receiver@example.com" }, new[] { "receiver2@example.com" } }));
                Assert.That(emails.Single(email => email.Receivers.Contains("receiver@example.com")).Body, Is.EqualTo("Jane Doe|5|" + Html + "|profile/receiver"));
                Assert.That(emails.Single(email => email.Receivers.Contains("receiver2@example.com")).Body, Is.EqualTo("Jane Doe|5|" + Html + "|profile/receiver2"));
            });
            await _emailMarkdownRenderer.ReceivedWithAnyArgs(1).RenderAsync(default, default, default);
        }

        [Test]
        public async Task NotifyAboutKudosSentAsync_SkipsReceiversWithoutAnEmailOrThePermission()
        {
            _permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), BasicPermissions.Kudos)
                .Returns(new List<string> { "receiver2@example.com" });

            await _sut.NotifyAboutKudosSentAsync(KudosSent("receiver", "receiver2", "no-email", "deleted"));

            Assert.That(SentEmails().Select(email => email.Receivers), Is.EqualTo(new[] { new[] { "receiver2@example.com" } }));
        }

        [Test]
        public async Task NotifyAboutKudosSentAsync_StillEmailsTheOthers_WhenOneFails()
        {
            _mailingService.SendEmailAsync(Arg.Is<EmailDto>(email => email.Receivers.Contains("receiver@example.com")))
                .Returns(Task.FromException(new FormatException("Bad address")));

            var failure = await Assert.ThrowsAsync<AggregateException>(async () => await _sut.NotifyAboutKudosSentAsync(KudosSent("receiver", "receiver2")));

            Assert.That(failure.InnerExceptions.Single(), Is.TypeOf<FormatException>());
            Assert.That(SentEmails().SelectMany(email => email.Receivers), Does.Contain("receiver2@example.com"));
        }

        private List<EmailDto> SentEmails() => _mailingService.ReceivedCalls()
            .Select(call => call.GetArguments()[0])
            .OfType<EmailDto>()
            .ToList();

        private static KudosSentNotificationDto KudosSent(params string[] receiverIds) => new()
        {
            OrganizationId = OrganizationId,
            SenderFullName = "Jane Doe",
            ReceiverIds = receiverIds,
            PointsPerReceiver = 5,
            Comment = Markdown
        };

        private static KudosLog KudosLog()
        {
            return new KudosLog
            {
                OrganizationId = OrganizationId,
                CreatedBy = "sender",
                EmployeeId = "receiver",
                Employee = new ApplicationUser { Id = "receiver", FirstName = "Ada", LastName = "Lovelace", Email = "receiver@example.com" },
                Points = 5,
                KudosTypeName = "Send",
                Comments = Markdown
            };
        }
    }
}
