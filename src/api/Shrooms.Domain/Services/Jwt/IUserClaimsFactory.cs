using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Domain.Services.Jwt
{
    public interface IUserClaimsFactory
    {
        Task<List<Claim>> CreateAsync(ApplicationUser user);
    }
}
