using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Domain.Services.Jwt
{
    public interface ISessionStampService
    {
        /// <summary>
        /// Whether the user's sign-in details are still those from when the session with this stamp began. See
        /// <see cref="SessionStamp"/> for what changes them.
        /// </summary>
        Task<bool> IsCurrentAsync(string sessionStamp, UserAndOrganizationDto userOrg);
    }
}
