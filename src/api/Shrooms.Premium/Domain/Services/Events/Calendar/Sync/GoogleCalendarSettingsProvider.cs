using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public class GoogleCalendarSettingsProvider : IGoogleCalendarSettingsProvider
    {
        public const string SectionName = "GoogleCalendarSync:Organizations";

        private readonly DbSet<Organization> _organizationsDbSet;
        private readonly IConfiguration _configuration;

        public GoogleCalendarSettingsProvider(IUnitOfWork2 uow, IConfiguration configuration)
        {
            _organizationsDbSet = uow.GetDbSet<Organization>();
            _configuration = configuration;
        }

        public async Task<GoogleCalendarSettings> FindAsync(int organizationId)
        {
            // Every join and leave asks; without any organization configured that costs no query.
            if (!_configuration.GetSection(SectionName).GetChildren().Any())
            {
                return null;
            }

            // Organization ids differ between tenants, short names do not, so the settings are
            // keyed by short name.
            var shortName = await _organizationsDbSet
                .Where(organization => organization.Id == organizationId)
                .Select(organization => organization.ShortName)
                .FirstOrDefaultAsync();

            if (string.IsNullOrWhiteSpace(shortName))
            {
                return null;
            }

            var section = _configuration.GetSection($"{SectionName}:{shortName}");

            var settings = new GoogleCalendarSettings
            {
                OrganizationShortName = shortName,
                ClientId = section["ClientId"],
                ClientSecret = section["ClientSecret"],
                RefreshToken = section["RefreshToken"],
                CalendarId = string.IsNullOrWhiteSpace(section["CalendarId"]) ? GoogleCalendarSettings.DefaultCalendarId : section["CalendarId"]
            };

            // A half-filled section would fail on every sync; treating it as "not connected"
            // keeps the organization on .ics invitations instead.
            var isComplete = !string.IsNullOrWhiteSpace(settings.ClientId)
                             && !string.IsNullOrWhiteSpace(settings.ClientSecret)
                             && !string.IsNullOrWhiteSpace(settings.RefreshToken);

            return isComplete ? settings : null;
        }
    }
}
