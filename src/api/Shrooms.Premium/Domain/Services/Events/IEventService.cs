using System;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events;

namespace Shrooms.Premium.Domain.Services.Events
{
    public interface IEventService
    {
        Task UpdateEventAsync(EditEventDto eventDto);
        Task<CreateEventDto> CreateEventAsync(CreateEventDto newEventDto);
        Task DeleteAsync(Guid id, UserAndOrganizationDto userOrg);
        Task CancelAsync(Guid id, string reason, UserAndOrganizationDto userOrg);
        Task ToggleEventPinAsync(Guid id);
        Task<EventDetailsDto> GetEventDetailsAsync(Guid id, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);
        Task<EventReportDetailsDto> GetReportEventDetailsAsync(Guid id, UserAndOrganizationDto userOrg);
        Task<EventEditDetailsDto> GetEventForEditingAsync(Guid id, UserAndOrganizationDto userOrg);
        Task CheckIfEventExistsAsync(string eventId, int organizationId);
        Task<SharedEventEmailDetailsDto> GetSharedEventDetailsAsync(Guid eventId, int organizationId);
    }
}
