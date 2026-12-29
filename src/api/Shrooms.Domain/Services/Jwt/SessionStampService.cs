using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Domain.Services.Jwt
{
    public class SessionStampService : ISessionStampService
    {
        private readonly DbSet<ApplicationUser> _users;

        public SessionStampService(IUnitOfWork2 uow)
        {
            _users = uow.GetDbSet<ApplicationUser>();
        }

        public async Task<bool> IsCurrentAsync(string sessionStamp, UserAndOrganizationDto userOrg)
        {
            var user = await _users
                .Where(candidate => candidate.Id == userOrg.UserId && candidate.OrganizationId == userOrg.OrganizationId)
                .Select(candidate => new { candidate.SecurityStamp })
                .FirstOrDefaultAsync();

            return user != null && SessionStamp.Matches(sessionStamp, user.SecurityStamp);
        }
    }
}
