using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Domain.Services.Jwt
{
    /// <summary>
    /// The claims every signed-in principal carries, whether it came from a JWT or a personal access
    /// token. MultiTenancyMiddleware picks the tenant from OrganizationName, and the controllers read
    /// the user and organization ids, so both sign-in paths must build them the same way.
    /// </summary>
    public class UserClaimsFactory : IUserClaimsFactory
    {
        private readonly ShroomsUserManager _userManager;
        private readonly IUnitOfWork2 _uow;

        public UserClaimsFactory(ShroomsUserManager userManager, IUnitOfWork2 uow)
        {
            _userManager = userManager;
            _uow = uow;
        }

        public async Task<List<Claim>> CreateAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);

            var orgShortName = await _uow.GetDbSet<Organization>()
                .Where(o => o.Id == user.OrganizationId)
                .Select(o => o.ShortName)
                .FirstOrDefaultAsync() ?? user.OrganizationId.ToString();

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.GivenName, $"{user.FirstName} {user.LastName}".Trim()),
                new Claim(WebApiConstants.ClaimOrganizationId, user.OrganizationId.ToString()),
                new Claim(WebApiConstants.ClaimOrganizationName, orgShortName),
            };

            foreach (var role in roles)
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            return claims;
        }
    }
}
