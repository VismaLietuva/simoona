using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Infrastructure.Configuration;
using Shrooms.Infrastructure.Email;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class MailingStrategyTests
    {
        private readonly string[] _recipients = { "one@one.qqq", "two@two.qqq", "three@three.qqq" };
        private IApplicationSettings _settings;
        private IMailSendingService _smtpService;
        private EmailDto _emailDto;

        [SetUp]
        public void TestInitializer()
        {
            _settings = Substitute.For<IApplicationSettings>();
            _smtpService = Substitute.For<IMailSendingService>();

            _smtpService.IsMailSenderConfigured().Returns(true);

            _emailDto = new EmailDto("sender", "senderemail@yes.no", _recipients, "subject", "body");
        }

        [Test]
        public async Task AllTo_SingleEmailSent()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.AllTo);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));

            // Act
            await service.SendEmailAsync(_emailDto);

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(1));
            Assert.That(_recipients, Is.EqualTo(actualSent[0].To.Select(x => x.Address)));
        }

        [Test]
        public async Task AllBcc_SingleEmailSent()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.AllBcc);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));

            // Act
            await service.SendEmailAsync(_emailDto);

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(1));
            Assert.That(_recipients, Is.EqualTo(actualSent[0].Bcc.Select(x => x.Address)));
            Assert.That(actualSent[0].To, Is.Empty);
        }

        [Test]
        public async Task AllBcc_CommaSeparatedReceiver_CountsEachMailbox()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.AllBcc);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));

            // Act
            await service.SendEmailAsync(new EmailDto("sender", "senderemail@yes.no", "one@one.qqq, Two <two@two.qqq>", "subject", "body"));

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(1));
            Assert.That(actualSent[0].Bcc.Select(x => x.Address), Is.EqualTo(new[] { "one@one.qqq", "two@two.qqq" }));
            Assert.That(actualSent[0].To, Is.Empty);
        }

        [Test]
        public async Task AllBcc_KeepReceiversInTo_PutsEveryMailboxIntoTo()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.AllBcc);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));
            var email = new EmailDto("sender", "senderemail@yes.no", "support@yes.no, Help <help@yes.no>", "subject", "body")
            {
                KeepReceiversInTo = true
            };

            // Act
            await service.SendEmailAsync(email);

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(1));
            Assert.That(actualSent[0].To.Select(x => x.Address), Is.EqualTo(new[] { "support@yes.no", "help@yes.no" }));
            Assert.That(actualSent[0].Bcc, Is.Empty);
        }

        [Test]
        public async Task AllBcc_SingleRecipient_PutIntoTo()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.AllBcc);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));

            // Act
            await service.SendEmailAsync(new EmailDto("sender", "senderemail@yes.no", "support@yes.no", "subject", "body"));

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(1));
            Assert.That(actualSent[0].To.Select(x => x.Address), Is.EqualTo(new[] { "support@yes.no" }));
            Assert.That(actualSent[0].Bcc, Is.Empty);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Unknown")]
        public void Settings_MissingOrInvalidStrategy_DefaultsToAllBcc(string configured)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { ["EmailBuildingStrategy"] = configured })
                .Build();

            var settings = new ApplicationSettings(configuration);

            Assert.That(settings.EmailBuildingStrategy, Is.EqualTo(EmailBuildingStrategy.AllBcc));
        }

        [Test]
        public async Task SingleTo_MultipleEmailsSent()
        {
            // Arrange
            _settings.EmailBuildingStrategy.Returns(EmailBuildingStrategy.SingleTo);
            var actualSent = new List<MailMessage>();
            TrackActualSent(actualSent);

            var service = new MailingService(_smtpService, _settings, new TelemetryClient(new TelemetryConfiguration()));

            // Act
            await service.SendEmailAsync(_emailDto);

            // Assert
            Assert.That(actualSent.Count, Is.EqualTo(3));
            Assert.That(_recipients, Is.EqualTo(actualSent.Select(x => x.To.Single().Address)));
        }

        [Test]
        public async Task SendEmailAsync_SendingFails_IsOnlyLoggedByDefault()
        {
            var service = ServiceWhoseServerFailsWith(new SmtpException("Server is down"));

            await Assert.DoesNotThrowAsync(async () => await service.SendEmailAsync(_emailDto));
        }

        [Test]
        public async Task SendEmailAsync_SendingFailsAndTheCallerRetries_Throws()
        {
            var service = ServiceWhoseServerFailsWith(new SmtpException("Server is down"));

            var ex = await Assert.ThrowsAsync<SmtpException>(async () => await service.SendEmailAsync(_emailDto with { ThrowOnSendFailure = true }));

            Assert.That(ex.Message, Is.EqualTo("Server is down"));
        }

        [Test]
        public async Task SendEmailAsync_OneReceiverTurnedDown_IsNotThrownSoTheOthersAreNotEmailedAgain()
        {
            var one = ServiceWhoseServerFailsWith(new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, _recipients[0]));
            var several = ServiceWhoseServerFailsWith(new SmtpFailedRecipientsException("Two failed", new[]
            {
                new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, _recipients[0]),
                new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, _recipients[1])
            }));

            await Assert.DoesNotThrowAsync(async () => await one.SendEmailAsync(_emailDto with { ThrowOnSendFailure = true }));
            await Assert.DoesNotThrowAsync(async () => await several.SendEmailAsync(_emailDto with { ThrowOnSendFailure = true }));
        }

        private MailingService ServiceWhoseServerFailsWith(SmtpException exception)
        {
            var server = Substitute.For<IMailSendingService>();
            server.IsMailSenderConfigured().Returns(true);
            server.SendAsync(Arg.Any<IEnumerable<MailMessage>>()).Returns(Task.FromException(exception));

            return new MailingService(server, _settings, new TelemetryClient(new TelemetryConfiguration()));
        }

        private void TrackActualSent(List<MailMessage> actualSent)
        {
            _smtpService
                .When(x => x.SendAsync(Arg.Any<IEnumerable<MailMessage>>()))
                .Do(callInfo => actualSent.AddRange(callInfo.Arg<IEnumerable<MailMessage>>()));
        }
    }
}
