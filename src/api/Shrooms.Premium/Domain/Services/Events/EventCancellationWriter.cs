using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models.Events;

namespace Shrooms.Premium.Domain.Services.Events
{
    public class EventCancellationWriter : IEventCancellationWriter
    {
        private readonly DbSet<Event> _eventsDbSet;

        public EventCancellationWriter(IUnitOfWork2 uow)
        {
            _eventsDbSet = uow.GetDbSet<Event>();
        }

        public async Task<bool> TryCancelAsync(Guid eventId, int organizationId, DateTime cancelledAt, string reason, string userId, Action beforeCommit)
        {
            var database = _eventsDbSet.GetService<ICurrentDbContext>().Context.Database;
            await using var transaction = await database.BeginTransactionAsync();

            // One UPDATE with the "not cancelled yet" check in its WHERE. Loading the event,
            // checking and saving would let two requests both pass the check, and the second
            // would overwrite the first one's reason and time.
            var updated = await _eventsDbSet
                .Where(e => e.Id == eventId && e.OrganizationId == organizationId && e.CancelledAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(e => e.CancelledAt, cancelledAt)
                    .SetProperty(e => e.CancellationReason, reason)
                    .SetProperty(e => e.Modified, cancelledAt)
                    .SetProperty(e => e.ModifiedBy, userId));

            if (updated == 0)
            {
                return false;
            }

            beforeCommit();
            await transaction.CommitAsync();

            return true;
        }
    }
}
