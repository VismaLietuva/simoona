using System;
using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events
{
    /// <summary>
    /// Keeps cancelling an event apart from everything a cancelled event refuses. Those
    /// operations check that the event is not cancelled and save later, so the whole operation,
    /// from reading the event to the save, has to run inside the lock.
    /// </summary>
    public interface IEventCancellationLock
    {
        /// <summary>Runs work that must not overlap a cancellation of the event. Such work may overlap itself.</summary>
        Task WhileNotCancellingAsync(Guid eventId, Func<Task> work);

        /// <summary>Runs the cancellation, once all work already in progress on the event has finished.</summary>
        Task WhileCancellingAsync(Guid eventId, Func<Task> work);
    }
}
