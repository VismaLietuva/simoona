namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public interface IGoogleCalendarClientFactory
    {
        IGoogleCalendarClient Create(GoogleCalendarSettings settings);
    }
}
