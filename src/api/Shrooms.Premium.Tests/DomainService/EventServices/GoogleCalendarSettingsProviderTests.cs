using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    [TestFixture]
    public class GoogleCalendarSettingsProviderTests
    {
        private const int VismaId = 1;
        private const int OtherId = 2;

        private IUnitOfWork2 _uow;

        [SetUp]
        public void SetUp()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _uow.MockDbSetForAsync(new List<Organization>
            {
                new Organization { Id = VismaId, ShortName = "visma" },
                new Organization { Id = OtherId, ShortName = "other" }
            });
        }

        [Test]
        public async Task FindAsync_OrganizationConfigured_ReadsItsSectionByShortName()
        {
            var sut = CreateSut(new Dictionary<string, string>
            {
                ["GoogleCalendarSync:Organizations:Visma:ClientId"] = "client",
                ["GoogleCalendarSync:Organizations:Visma:ClientSecret"] = "secret",
                ["GoogleCalendarSync:Organizations:Visma:RefreshToken"] = "token"
            });

            var settings = await sut.FindAsync(VismaId);

            Assert.That(settings.OrganizationShortName, Is.EqualTo("visma"));
            Assert.That(settings.RefreshToken, Is.EqualTo("token"));
            Assert.That(settings.CalendarId, Is.EqualTo("primary"));
            Assert.That(await sut.FindAsync(OtherId), Is.Null);
        }

        [Test]
        public async Task FindAsync_SectionMissingRefreshToken_TreatsOrganizationAsNotConnected()
        {
            var sut = CreateSut(new Dictionary<string, string>
            {
                ["GoogleCalendarSync:Organizations:visma:ClientId"] = "client",
                ["GoogleCalendarSync:Organizations:visma:ClientSecret"] = "secret"
            });

            Assert.That(await sut.FindAsync(VismaId), Is.Null);
        }

        [Test]
        public async Task FindAsync_UnknownOrganization_ReturnsNull()
        {
            var sut = CreateSut(new Dictionary<string, string>());

            Assert.That(await sut.FindAsync(404), Is.Null);
        }

        private GoogleCalendarSettingsProvider CreateSut(Dictionary<string, string> values)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            return new GoogleCalendarSettingsProvider(_uow, configuration);
        }
    }
}
