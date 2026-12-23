using System;
using System.Threading.Tasks;
using Shrooms.Premium.Domain.Services.Events;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    /// <summary>
    /// Runs the work without a lock, which needs a real SQL Server. <see cref="OnAcquired"/>
    /// stands for whatever another request finished while this one was waiting for the lock.
    /// </summary>
    internal class UnlockedEventCancellation : IEventCancellationLock
    {
        public Action OnAcquired { get; set; }

        public Task WhileNotCancellingAsync(Guid eventId, Func<Task> work) => RunAsync(work);

        public Task WhileCancellingAsync(Guid eventId, Func<Task> work) => RunAsync(work);

        private Task RunAsync(Func<Task> work)
        {
            OnAcquired?.Invoke();
            return work();
        }
    }
}
