using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Domain.Services.Jwt
{
    public interface ISessionStampService
    {
        /// <summary>Whether the user's password is still the one from when the session with this stamp began.</summary>
        Task<bool> IsCurrentAsync(string sessionStamp, UserAndOrganizationDto userOrg);
    }
}
