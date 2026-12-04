using NUnit.Framework;
using Shrooms.Domain.Services.UserPreferences;

namespace Shrooms.Tests.DomainService.UserPreferences
{
    [TestFixture]
    public class UserPreferencesDocumentTests
    {
        private const string Widgets = UserPreferencesDocument.WidgetsSection;
        private const string Favorites = UserPreferencesDocument.SidebarFavoritesSection;

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("{not json")]
        [TestCase("42")]
        public void GetSection_NothingReadableStored_ReturnsNull(string stored)
        {
            Assert.That(UserPreferencesDocument.GetSection(stored, Widgets), Is.Null);
        }

        [Test]
        public void GetSection_LegacyBareArray_IsTheWidgetsSection()
        {
            const string stored = "[{\"id\":\"polls\",\"visible\":true}]";

            Assert.That(UserPreferencesDocument.GetSection(stored, Widgets), Is.EqualTo(stored));
            Assert.That(UserPreferencesDocument.GetSection(stored, Favorites), Is.Null);
        }

        [Test]
        public void GetSection_Document_ReturnsOnlyTheRequestedSection()
        {
            const string stored = "{\"widgets\":[{\"id\":\"polls\",\"visible\":false}],\"sidebarFavorites\":[\"events\"]}";

            Assert.That(UserPreferencesDocument.GetSection(stored, Widgets), Is.EqualTo("[{\"id\":\"polls\",\"visible\":false}]"));
            Assert.That(UserPreferencesDocument.GetSection(stored, Favorites), Is.EqualTo("[\"events\"]"));
        }

        [Test]
        public void SetSection_NothingStored_StartsADocument()
        {
            var result = UserPreferencesDocument.SetSection(null, Favorites, "[\"events\"]");

            Assert.That(result, Is.EqualTo("{\"sidebarFavorites\":[\"events\"]}"));
        }

        [Test]
        public void SetSection_LegacyBareArray_KeepsTheWidgets()
        {
            var result = UserPreferencesDocument.SetSection("[{\"id\":\"polls\",\"visible\":true}]", Favorites, "[\"events\"]");

            Assert.That(result, Is.EqualTo("{\"widgets\":[{\"id\":\"polls\",\"visible\":true}],\"sidebarFavorites\":[\"events\"]}"));
        }

        [Test]
        public void SetSection_ReplacesOnlyItsOwnSection()
        {
            const string stored = "{\"widgets\":[{\"id\":\"polls\",\"visible\":true}],\"sidebarFavorites\":[\"events\"]}";

            var result = UserPreferencesDocument.SetSection(stored, Widgets, "[{\"id\":\"birthdays\",\"visible\":false}]");

            Assert.That(result, Is.EqualTo("{\"widgets\":[{\"id\":\"birthdays\",\"visible\":false}],\"sidebarFavorites\":[\"events\"]}"));
        }

        [Test]
        public void SetSection_CorruptStoredValue_IsReplacedByANewDocument()
        {
            var result = UserPreferencesDocument.SetSection("{not json", Widgets, "[]");

            Assert.That(result, Is.EqualTo("{\"widgets\":[]}"));
        }

        [Test]
        public void SetText_KeepsTheOtherSections_AndIsReadBack()
        {
            const string stored = "{\"widgets\":[{\"id\":\"polls\",\"visible\":true}],\"theme\":\"light\"}";

            var result = UserPreferencesDocument.SetText(stored, UserPreferencesDocument.ThemeSection, "dark");

            Assert.That(result, Is.EqualTo("{\"widgets\":[{\"id\":\"polls\",\"visible\":true}],\"theme\":\"dark\"}"));
            Assert.That(UserPreferencesDocument.GetText(result, UserPreferencesDocument.ThemeSection), Is.EqualTo("dark"));
        }

        [TestCase(null)]
        [TestCase("{not json")]
        [TestCase("{\"widgets\":[]}")]
        [TestCase("{\"theme\":42}")]
        [TestCase("{\"theme\":[\"dark\"]}")]
        [TestCase("{\"theme\":null}")]
        public void GetText_NoTextStoredInTheSection_ReturnsNull(string stored)
        {
            Assert.That(UserPreferencesDocument.GetText(stored, UserPreferencesDocument.ThemeSection), Is.Null);
        }

        [Test]
        public void SetFlag_KeepsTheOtherSections_AndIsReadBack()
        {
            const string stored = "{\"theme\":\"dark\",\"kudosCelebration\":true}";

            var result = UserPreferencesDocument.SetFlag(stored, UserPreferencesDocument.KudosCelebrationSection, false);

            Assert.That(result, Is.EqualTo("{\"theme\":\"dark\",\"kudosCelebration\":false}"));
            Assert.That(UserPreferencesDocument.GetFlag(result, UserPreferencesDocument.KudosCelebrationSection), Is.False);
        }

        [TestCase(null)]
        [TestCase("{\"theme\":\"dark\"}")]
        [TestCase("{\"kudosCelebration\":\"off\"}")]
        [TestCase("{\"kudosCelebration\":0}")]
        [TestCase("{\"kudosCelebration\":null}")]
        public void GetFlag_NoFlagStoredInTheSection_ReturnsNull(string stored)
        {
            Assert.That(UserPreferencesDocument.GetFlag(stored, UserPreferencesDocument.KudosCelebrationSection), Is.Null);
        }
    }
}
