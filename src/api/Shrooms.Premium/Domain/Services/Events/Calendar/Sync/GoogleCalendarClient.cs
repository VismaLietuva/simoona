using System.Net;
using System.Threading.Tasks;
using Google;
using Google.Apis;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public sealed class GoogleCalendarClient : IGoogleCalendarClient
    {
        private const string ApplicationName = "Simoona";

        private readonly GoogleAuthorizationCodeFlow _flow;
        private readonly CalendarService _service;

        public GoogleCalendarClient(GoogleCalendarSettings settings)
        {
            // The account signed in once and Simoona keeps only its refresh token; the flow
            // trades it for a short-lived access token when a request needs one.
            _flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets { ClientId = settings.ClientId, ClientSecret = settings.ClientSecret },
                Scopes = new[] { CalendarService.Scope.CalendarEvents }
            });

            var credential = new UserCredential(_flow, settings.OrganizationShortName, new TokenResponse { RefreshToken = settings.RefreshToken });

            _service = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = ApplicationName
            });
        }

        public async Task<Event> GetAsync(string calendarId, string eventId)
        {
            try
            {
                return await _service.Events.Get(calendarId, eventId).ExecuteAsync();
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return null;
            }
        }

        public async Task InsertAsync(string calendarId, Event body, bool notifyAttendees)
        {
            var request = _service.Events.Insert(body, calendarId);
            request.SendUpdates = notifyAttendees
                ? EventsResource.InsertRequest.SendUpdatesEnum.All
                : EventsResource.InsertRequest.SendUpdatesEnum.None;

            try
            {
                await request.ExecuteAsync();
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Conflict)
            {
                throw new GoogleCalendarConflictException($"Calendar entry {body.Id} exists already.", ex);
            }
        }

        public async Task PatchAsync(string calendarId, string eventId, Event body, bool notifyAttendees)
        {
            var request = _service.Events.Patch(body, calendarId, eventId);
            request.SendUpdates = notifyAttendees
                ? EventsResource.PatchRequest.SendUpdatesEnum.All
                : EventsResource.PatchRequest.SendUpdatesEnum.None;
            request.ETagAction = body.ETag == null ? ETagAction.Ignore : ETagAction.IfMatch;

            try
            {
                await request.ExecuteAsync();
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.PreconditionFailed)
            {
                throw new GoogleCalendarConflictException($"Calendar entry {eventId} changed since it was read.", ex);
            }
        }

        public async Task DeleteAsync(string calendarId, string eventId, string etag, bool notifyAttendees)
        {
            var request = _service.Events.Delete(calendarId, eventId);
            request.SendUpdates = notifyAttendees
                ? EventsResource.DeleteRequest.SendUpdatesEnum.All
                : EventsResource.DeleteRequest.SendUpdatesEnum.None;

            if (etag != null)
            {
                // A delete has no body to carry the ETag, so the header is set by hand.
                request.ModifyRequest = message => message.Headers.TryAddWithoutValidation("If-Match", etag);
            }

            try
            {
                await request.ExecuteAsync();
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.PreconditionFailed)
            {
                throw new GoogleCalendarConflictException($"Calendar entry {eventId} changed since it was read.", ex);
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                // Deleted already, by an earlier run or by hand.
            }
        }

        public void Dispose()
        {
            _service.Dispose();
            _flow.Dispose();
        }
    }
}
