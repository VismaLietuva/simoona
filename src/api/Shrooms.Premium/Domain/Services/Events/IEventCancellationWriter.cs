using System;
using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events
{
    public interface IEventCancellationWriter
    {
        /// <summary>
        /// Marks the event cancelled, but only if it is not cancelled yet. The check and the
        /// write are one statement, so of several requests arriving together exactly one gets
        /// <c>true</c>; the rest get <c>false</c> and must not notify anyone.
        /// </summary>
        Task<bool> TryCancelAsync(Guid eventId, int organizationId, DateTime cancelledAt, string reason, string userId);
    }
}
