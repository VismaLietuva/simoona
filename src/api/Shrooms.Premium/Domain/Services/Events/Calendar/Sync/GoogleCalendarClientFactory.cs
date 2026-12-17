namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public class GoogleCalendarClientFactory : IGoogleCalendarClientFactory
    {
        public IGoogleCalendarClient Create(GoogleCalendarSettings settings) => new GoogleCalendarClient(settings);
    }
}
