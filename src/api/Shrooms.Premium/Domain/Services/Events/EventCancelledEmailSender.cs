using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.Services.Email.Event;

namespace Shrooms.Premium.Domain.Services.Events
{
    public class EventCancelledEmailSender : IEventCancelledEmailSender
    {
        private readonly DbSet<Event> _eventsDbSet;
        private readonly IEventCancellationLock _cancellationLock;
        private readonly IEventNotificationService _notificationService;
        private readonly ILogger<EventCancelledEmailSender> _logger;

        public EventCancelledEmailSender(
            IUnitOfWork2 uow,
            IEventCancellationLock cancellationLock,
            IEventNotificationService notificationService,
            ILogger<EventCancelledEmailSender> logger)
        {
            _eventsDbSet = uow.GetDbSet<Event>();
            _cancellationLock = cancellationLock;
            _notificationService = notificationService;
            _logger = logger;
        }

        public async Task SendAsync(EventCancelledEmailDto email)
        {
            // The job is queued just before the cancellation commits, so it can start too early.
            // Waiting for the lock lets that request finish first, one way or the other.
            var isCancelled = false;
            await _cancellationLock.WhileNotCancellingAsync(email.EventId, async () => isCancelled = await IsCancelledAsync(email));

            if (!isCancelled)
            {
                _logger.LogWarning("The cancellation of event {EventId} was not saved, so nobody is emailed about it.", email.EventId);
                return;
            }

            await _notificationService.NotifyEventCancelledAsync(email.EventName, email.EventId, email.Reason, email.OrganizationId, email.UserIds);
        }

        // Compares the time as well: after a failed attempt the host can cancel again, and that
        // cancellation has its own email. An event deleted since then was still cancelled.
        private Task<bool> IsCancelledAsync(EventCancelledEmailDto email) =>
            _eventsDbSet
                .IgnoreQueryFilters()
                .AnyAsync(e => e.Id == email.EventId && e.OrganizationId == email.OrganizationId && e.CancelledAt == email.CancelledAt);
    }
}
