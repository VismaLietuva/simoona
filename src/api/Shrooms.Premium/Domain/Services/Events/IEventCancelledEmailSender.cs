using System.Threading.Tasks;
using Shrooms.Premium.DataTransferObjects.Models.Events;

namespace Shrooms.Premium.Domain.Services.Events
{
    public interface IEventCancelledEmailSender
    {
        /// <summary>
        /// Emails everyone on the list, unless the cancellation was rolled back after the job was
        /// queued. Throws when the email could not be sent, so that the job is retried.
        /// </summary>
        Task SendAsync(EventCancelledEmailDto email);
    }
}
