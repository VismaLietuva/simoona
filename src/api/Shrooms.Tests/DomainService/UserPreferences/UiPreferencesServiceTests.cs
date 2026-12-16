using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Users;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.UserPreferences;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService.UserPreferences
{
    [TestFixture]
    public class UiPreferencesServiceTests
    {
        private const string UserId = "user-1";
        private const int OrganizationId = 2;

        private IUnitOfWork2 _uow;
        private ApplicationUser _user;
        private UiPreferencesService _sut;
        private SidebarFavoritesService _favorites;

        [SetUp]
        public void TestInitializer()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _user = new ApplicationUser { Id = UserId, OrganizationId = OrganizationId, Settings = new UserSettings() };
            _uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                _user,
                new ApplicationUser { Id = "someone-else", OrganizationId = OrganizationId, Settings = new UserSettings { CultureCode = "lt-LT", Preferences = "{\"theme\":\"dark\"}" } }
            });

            _sut = new UiPreferencesService(_uow);
            _favorites = new SidebarFavoritesService(_uow);
        }

        [Test]
        public async Task GetAsync_NeverSaved_ReturnsNulls()
        {
            var preferences = await _sut.GetAsync(UserOrg());

            Assert.That(preferences.Theme, Is.Null);
            Assert.That(preferences.Locale, Is.Null);
            Assert.That(preferences.KudosCelebration, Is.Null);
            Assert.That(preferences.SeasonalThemesByDefault, Is.Null);
            Assert.That(preferences.SeasonalThemeSeen, Is.Null);
            Assert.That(preferences.SeasonalThemeKept, Is.Null);
        }

        [Test]
        public async Task SaveAsync_SeasonalThemeAnswer_IsReadBack()
        {
            await _sut.SaveAsync(new UiPreferencesDto { SeasonalThemeSeen = "halloween-2026", SeasonalThemeKept = false }, UserOrg());

            var preferences = await _sut.GetAsync(UserOrg());
            Assert.That(preferences.SeasonalThemeSeen, Is.EqualTo("halloween-2026"));
            Assert.That(preferences.SeasonalThemeKept, Is.False);
            Assert.That(preferences.SeasonalThemesByDefault, Is.Null);
            Assert.That(_user.Settings.Preferences, Is.EqualTo("{\"seasonalThemeSeen\":\"halloween-2026\",\"seasonalThemeKept\":false}"));
        }

        [Test]
        public async Task SaveAsync_SeasonalThemesByDefault_KeepsTheOtherValues()
        {
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark", SeasonalThemeSeen = "furious-2026", SeasonalThemeKept = true }, UserOrg());

            await _sut.SaveAsync(new UiPreferencesDto { SeasonalThemesByDefault = false }, UserOrg());

            var preferences = await _sut.GetAsync(UserOrg());
            Assert.That(preferences.SeasonalThemesByDefault, Is.False);
            Assert.That(preferences.SeasonalThemeSeen, Is.EqualTo("furious-2026"));
            Assert.That(preferences.SeasonalThemeKept, Is.True);
            Assert.That(preferences.Theme, Is.EqualTo("dark"));
        }

        [TestCase("")]
        [TestCase("Halloween-2026")]
        [TestCase("halloween 2026")]
        [TestCase("halloween-2026\n")]
        [TestCase("2026-halloween")]
        public async Task SaveAsync_NotShapedLikeASeason_Throws(string season)
        {
            await AssertInvalid(new UiPreferencesDto { SeasonalThemeSeen = season });
        }

        [TestCase(true, "{\"kudosCelebration\":true}")]
        [TestCase(false, "{\"kudosCelebration\":false}")]
        public async Task SaveAsync_KudosCelebration_IsReadBack(bool enabled, string expectedDocument)
        {
            await _sut.SaveAsync(new UiPreferencesDto { KudosCelebration = enabled }, UserOrg());

            Assert.That((await _sut.GetAsync(UserOrg())).KudosCelebration, Is.EqualTo(enabled));
            Assert.That(_user.Settings.Preferences, Is.EqualTo(expectedDocument));
        }

        [Test]
        public async Task SaveAsync_KudosCelebration_KeepsThemeAndLocale()
        {
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark", Locale = "lt" }, UserOrg());

            await _sut.SaveAsync(new UiPreferencesDto { KudosCelebration = false }, UserOrg());
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "light" }, UserOrg());

            var preferences = await _sut.GetAsync(UserOrg());
            Assert.That(preferences.Theme, Is.EqualTo("light"));
            Assert.That(preferences.Locale, Is.EqualTo("lt"));
            Assert.That(preferences.KudosCelebration, Is.False);
        }

        [Test]
        public void GetAsync_CancelledToken_StopsTheQuery()
        {
            Assert.That(
                async () => await _sut.GetAsync(UserOrg(), new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public async Task SaveAsync_Theme_IsReadBack()
        {
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "halloween" }, UserOrg());

            var preferences = await _sut.GetAsync(UserOrg());
            Assert.That(preferences.Theme, Is.EqualTo("halloween"));
            Assert.That(preferences.Locale, Is.Null);
            Assert.That(_user.Settings.Preferences, Is.EqualTo("{\"theme\":\"halloween\"}"));
            await _uow.Received(1).SaveChangesAsync(UserId);
        }

        [Test]
        public async Task SaveAsync_ThemeOrSwitch_LeavesTheCultureAlone()
        {
            _user.Settings.CultureCode = "lt-LT";

            await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark", KudosCelebration = false }, UserOrg());

            Assert.That(_user.Settings.CultureCode, Is.EqualTo("lt-LT"));
        }

        [TestCase("en-US", "en")]
        [TestCase("lt-LT", "lt")]
        public async Task GetAsync_Locale_IsTheLanguageOfTheUsersCulture(string cultureCode, string expectedLocale)
        {
            // Set at registration or in the general settings, never through this service.
            _user.Settings.CultureCode = cultureCode;

            Assert.That((await _sut.GetAsync(UserOrg())).Locale, Is.EqualTo(expectedLocale));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public async Task GetAsync_UserWithoutACulture_HasNoLocale(string cultureCode)
        {
            _user.Settings.CultureCode = cultureCode;

            Assert.That((await _sut.GetAsync(UserOrg())).Locale, Is.Null);
        }

        [Test]
        public async Task SaveAsync_OnlyOneValue_KeepsTheOther()
        {
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark", Locale = "lt" }, UserOrg());

            await _sut.SaveAsync(new UiPreferencesDto { Locale = "en" }, UserOrg());
            await _sut.SaveAsync(new UiPreferencesDto { Theme = "system" }, UserOrg());

            var preferences = await _sut.GetAsync(UserOrg());
            Assert.That(preferences.Theme, Is.EqualTo("system"));
            Assert.That(preferences.Locale, Is.EqualTo("en"));
        }

        [Test]
        public async Task SaveAsync_KeepsTheOtherSections()
        {
            await _favorites.SaveAsync("[\"events\"]", UserOrg());

            await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark" }, UserOrg());
            await _favorites.SaveAsync("[\"kudos\"]", UserOrg());

            Assert.That(await _favorites.GetAsync(UserOrg()), Is.EqualTo("[\"kudos\"]"));
            Assert.That((await _sut.GetAsync(UserOrg())).Theme, Is.EqualTo("dark"));
        }

        [Test]
        public async Task SaveAsync_UserWithoutSettingsRow_CreatesIt()
        {
            _user.Settings = null;

            await _sut.SaveAsync(new UiPreferencesDto { Locale = "lt" }, UserOrg());

            Assert.That(_user.Settings.CultureCode, Is.EqualTo("lt-LT"));
            Assert.That(_user.Settings.Preferences, Is.Null);
        }

        [TestCase("en", "en-US", "en")]
        [TestCase("lt", "lt-LT", "lt")]
        [TestCase("LT", "lt-LT", "lt")]
        [TestCase("en-GB", "en-US", "en")]
        [TestCase("en-x-pirate", "en-US", "en")]
        public async Task SaveAsync_Locale_IsSavedAsTheSupportedCultureOfItsLanguage(string locale, string expectedCulture, string expectedLocale)
        {
            await _sut.SaveAsync(new UiPreferencesDto { Locale = locale }, UserOrg());

            Assert.That(_user.Settings.CultureCode, Is.EqualTo(expectedCulture));
            Assert.That(_user.Settings.Preferences, Is.Null, "the language is not a section of the preferences document");
            Assert.That((await _sut.GetAsync(UserOrg())).Locale, Is.EqualTo(expectedLocale));
        }

        [TestCase("de")]
        [TestCase("fr-FR")]
        [TestCase("zz")]
        public async Task SaveAsync_LanguageTheBackendDoesNotSupport_Throws(string locale)
        {
            await AssertInvalid(new UiPreferencesDto { Locale = locale });
        }

        [Test]
        public async Task SaveAsync_NothingToSave_Throws()
        {
            await AssertInvalid(new UiPreferencesDto());
            await AssertInvalid(null);
        }

        [TestCase("")]
        [TestCase("Dark")]
        [TestCase("dark mode")]
        [TestCase("dark\n")]
        [TestCase("<script>")]
        [TestCase("-dark")]
        public async Task SaveAsync_NotShapedLikeAThemeName_Throws(string theme)
        {
            await AssertInvalid(new UiPreferencesDto { Theme = theme });
        }

        [TestCase("")]
        [TestCase("e")]
        [TestCase("english")]
        [TestCase("en_GB")]
        [TestCase("en-")]
        [TestCase("lt\n")]
        public async Task SaveAsync_NotShapedLikeALocale_Throws(string locale)
        {
            await AssertInvalid(new UiPreferencesDto { Locale = locale });
        }

        [Test]
        public async Task SaveAsync_TooLong_Throws()
        {
            await AssertInvalid(new UiPreferencesDto { Theme = new string('a', UiPreferencesService.MaxThemeLength + 1) });
            await AssertInvalid(new UiPreferencesDto { Locale = "en" + string.Concat(System.Linq.Enumerable.Repeat("-abcdefgh", 4)) });
            await AssertInvalid(new UiPreferencesDto { SeasonalThemeSeen = new string('a', UiPreferencesService.MaxSeasonLength + 1) });
        }

        [Test]
        public async Task SaveAsync_OneValueInvalid_SavesNeither()
        {
            await AssertInvalid(new UiPreferencesDto { Theme = "dark", Locale = "not a locale" });
        }

        [Test]
        public async Task SaveAsync_UserInAnotherOrganization_Throws()
        {
            var otherOrg = new UserAndOrganizationDto { UserId = UserId, OrganizationId = OrganizationId + 1 };

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _sut.SaveAsync(new UiPreferencesDto { Theme = "dark" }, otherOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UserNotFound));
        }

        private async Task AssertInvalid(UiPreferencesDto preferences)
        {
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _sut.SaveAsync(preferences, UserOrg()));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UiPreferencesInvalid));
            Assert.That(_user.Settings.CultureCode, Is.Null);
            Assert.That(_user.Settings.Preferences, Is.Null);
        }

        private static UserAndOrganizationDto UserOrg()
        {
            return new UserAndOrganizationDto { UserId = UserId, OrganizationId = OrganizationId };
        }
    }
}
