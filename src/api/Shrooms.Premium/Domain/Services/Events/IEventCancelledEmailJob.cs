using System.Threading.Tasks;
using Shrooms.Premium.DataTransferObjects.Models.Events;

namespace Shrooms.Premium.Domain.Services.Events
{
    /// <summary>The Hangfire entry point: sets the tenant, then runs <see cref="IEventCancelledEmailSender"/>.</summary>
    public interface IEventCancelledEmailJob
    {
        Task SendAsync(EventCancelledEmailDto email, string tenantName);
    }
}
