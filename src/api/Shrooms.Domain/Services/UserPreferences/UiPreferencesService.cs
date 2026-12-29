using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Users;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Extensions;

namespace Shrooms.Domain.Services.UserPreferences
{
    /// <summary>
    /// What the user picked in the web client: the theme, the interface language,
    /// the kudos celebration switch and the seasonal theme answers. All but the
    /// language are sections of the user's preferences document. The language is the user's one language,
    /// <c>UserSettings.CultureCode</c>: the client sends its locale (<c>lt</c>)
    /// and it is stored as the supported culture of that language (<c>lt-LT</c>),
    /// so what the backend translates follows the language of the interface.
    /// </summary>
    public class UiPreferencesService : IUiPreferencesService
    {
        public const int MaxThemeLength = 32;
        public const int MaxLocaleLength = 35;
        public const int MaxSeasonLength = 32;

        // Which themes and seasons exist is the client's business: it adds
        // seasonal themes without a backend change and falls back when it reads
        // one it no longer has. The server only guarantees the shape.
        // \z, not $: $ would also accept a trailing line break.
        private static readonly Regex _themeShape = new(@"^[a-z][a-z0-9-]*\z", RegexOptions.Compiled);
        private static readonly Regex _localeShape = new(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8})*\z", RegexOptions.Compiled);

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<ApplicationUser> _usersDbSet;

        public UiPreferencesService(IUnitOfWork2 uow)
        {
            _uow = uow;
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
        }

        public async Task<UiPreferencesDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var stored = await _usersDbSet
                .Where(user => user.Id == userOrg.UserId && user.OrganizationId == userOrg.OrganizationId)
                .Select(user => new { user.Settings.Preferences, user.Settings.CultureCode })
                .FirstOrDefaultAsync(cancellationToken);

            return new UiPreferencesDto
            {
                Theme = UserPreferencesDocument.GetText(stored?.Preferences, UserPreferencesDocument.ThemeSection),
                Locale = ToLocale(stored?.CultureCode),
                KudosCelebration = UserPreferencesDocument.GetFlag(stored?.Preferences, UserPreferencesDocument.KudosCelebrationSection),
                SeasonalThemesByDefault = UserPreferencesDocument.GetFlag(stored?.Preferences, UserPreferencesDocument.SeasonalThemesByDefaultSection),
                SeasonalThemeSeen = UserPreferencesDocument.GetText(stored?.Preferences, UserPreferencesDocument.SeasonalThemeSeenSection),
                SeasonalThemeKept = UserPreferencesDocument.GetFlag(stored?.Preferences, UserPreferencesDocument.SeasonalThemeKeptSection)
            };
        }

        public async Task SaveAsync(UiPreferencesDto preferences, UserAndOrganizationDto userOrg)
        {
            var culture = Validate(preferences);

            var user = await _usersDbSet
                .Include(u => u.Settings)
                .FirstOrDefaultAsync(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId);

            if (user == null)
            {
                throw new ValidationException(ErrorCodes.UserNotFound, "User not found");
            }

            var settings = user.GetOrCreateSettings();

            // Each control in the client saves only its own value and leaves the others alone.
            if (preferences.Theme != null)
            {
                settings.Preferences = UserPreferencesDocument.SetText(settings.Preferences, UserPreferencesDocument.ThemeSection, preferences.Theme);
            }

            if (culture != null)
            {
                settings.CultureCode = culture.Name;
            }

            if (preferences.KudosCelebration != null)
            {
                settings.Preferences = UserPreferencesDocument.SetFlag(settings.Preferences, UserPreferencesDocument.KudosCelebrationSection, preferences.KudosCelebration.Value);
            }

            if (preferences.SeasonalThemesByDefault != null)
            {
                settings.Preferences = UserPreferencesDocument.SetFlag(settings.Preferences, UserPreferencesDocument.SeasonalThemesByDefaultSection, preferences.SeasonalThemesByDefault.Value);
            }

            if (preferences.SeasonalThemeSeen != null)
            {
                settings.Preferences = UserPreferencesDocument.SetText(settings.Preferences, UserPreferencesDocument.SeasonalThemeSeenSection, preferences.SeasonalThemeSeen);
            }

            if (preferences.SeasonalThemeKept != null)
            {
                settings.Preferences = UserPreferencesDocument.SetFlag(settings.Preferences, UserPreferencesDocument.SeasonalThemeKeptSection, preferences.SeasonalThemeKept.Value);
            }

            await _uow.SaveUserSettingsAsync(userOrg.UserId);
        }

        // Returns the culture to store for the locale, or null when no locale was sent.
        private static CultureInfo Validate(UiPreferencesDto preferences)
        {
            if (preferences == null ||
                (preferences.Theme == null &&
                 preferences.Locale == null &&
                 preferences.KudosCelebration == null &&
                 preferences.SeasonalThemesByDefault == null &&
                 preferences.SeasonalThemeSeen == null &&
                 preferences.SeasonalThemeKept == null))
            {
                throw Invalid();
            }

            if (preferences.Theme != null && (preferences.Theme.Length > MaxThemeLength || !_themeShape.IsMatch(preferences.Theme)))
            {
                throw Invalid();
            }

            if (preferences.SeasonalThemeSeen != null &&
                (preferences.SeasonalThemeSeen.Length > MaxSeasonLength || !_themeShape.IsMatch(preferences.SeasonalThemeSeen)))
            {
                throw Invalid();
            }

            if (preferences.Locale == null)
            {
                return null;
            }

            if (preferences.Locale.Length > MaxLocaleLength || !_localeShape.IsMatch(preferences.Locale))
            {
                throw Invalid();
            }

            return ToSupportedCulture(preferences.Locale) ?? throw Invalid();
        }

        // By language, so a regional or private variant of a supported language
        // (en-GB) is stored as that language's supported culture (en-US).
        private static CultureInfo ToSupportedCulture(string locale)
        {
            var language = locale.Split('-')[0];

            return BusinessLayerConstants.SupportedLanguages
                .FirstOrDefault(culture => string.Equals(culture.TwoLetterISOLanguageName, language, StringComparison.OrdinalIgnoreCase));
        }

        // Null when the user has no culture yet, or one this server does not know.
        private static string ToLocale(string cultureCode)
        {
            if (string.IsNullOrWhiteSpace(cultureCode))
            {
                return null;
            }

            try
            {
                return CultureInfo.GetCultureInfo(cultureCode).TwoLetterISOLanguageName;
            }
            catch (CultureNotFoundException)
            {
                return null;
            }
        }

        private static ValidationException Invalid()
        {
            return new ValidationException(ErrorCodes.UiPreferencesInvalid, "Invalid interface preferences");
        }
    }
}
