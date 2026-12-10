using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.McpAccess;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Domain.Services.McpAccess
{
    public class McpAccessService : IMcpAccessService
    {
        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<McpAccessUser> _accessUsers;
        private readonly DbSet<PersonalAccessToken> _tokens;
        private readonly DbSet<ApplicationUser> _users;
        private readonly ISystemClock _clock;

        public McpAccessService(IUnitOfWork2 uow, ISystemClock clock)
        {
            _uow = uow;
            _accessUsers = uow.GetDbSet<McpAccessUser>();
            _tokens = uow.GetDbSet<PersonalAccessToken>();
            _users = uow.GetDbSet<ApplicationUser>();
            _clock = clock;
        }

        public async Task<IEnumerable<McpAccessUserDto>> GetUsersAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var now = _clock.UtcNow;

            return await _accessUsers
                .AsNoTracking()
                .Where(access => access.OrganizationId == userOrg.OrganizationId && !access.User.IsDeleted)
                .OrderBy(access => access.User.FirstName)
                .ThenBy(access => access.User.LastName)
                .Select(access => new McpAccessUserDto
                {
                    UserId = access.UserId,
                    FullName = access.User.FirstName + " " + access.User.LastName,
                    Email = access.User.Email,
                    PictureId = access.User.PictureId,
                    GrantedAt = access.Created,
                    ActiveTokens = _tokens.Count(token =>
                        token.OrganizationId == access.OrganizationId &&
                        token.UserId == access.UserId &&
                        token.RevokedAt == null &&
                        (token.Kind == PersonalAccessTokenKind.OAuth ? token.RefreshExpiresAt > now : token.ExpiresAt > now)),
                    LastUsedAt = _tokens
                        .Where(token => token.OrganizationId == access.OrganizationId && token.UserId == access.UserId)
                        .Max(token => token.LastUsedAt)
                })
                .ToListAsync(cancellationToken);
        }

        public async Task GrantAsync(string userId, UserAndOrganizationDto userOrg)
        {
            var userExists = await _users.AnyAsync(user =>
                user.Id == userId &&
                user.OrganizationId == userOrg.OrganizationId &&
                !user.IsDeleted);

            if (!userExists)
            {
                throw new ValidationException(ErrorCodes.UserNotFound, "User not found");
            }

            if (await _accessUsers.AnyAsync(access => access.OrganizationId == userOrg.OrganizationId && access.UserId == userId))
            {
                return;
            }

            _accessUsers.Add(new McpAccessUser { OrganizationId = userOrg.OrganizationId, UserId = userId });
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task RemoveAsync(string userId, UserAndOrganizationDto userOrg)
        {
            var access = await _accessUsers.FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.UserId == userId);
            if (access != null)
            {
                _accessUsers.Remove(access);
            }

            // Revoke rather than rely on the access check alone: granting access again later must not
            // bring old, possibly forgotten tokens back to life.
            var now = _clock.UtcNow;
            var tokens = await _tokens
                .Where(token => token.OrganizationId == userOrg.OrganizationId && token.UserId == userId && token.RevokedAt == null)
                .ToListAsync();

            foreach (var token in tokens)
            {
                token.RevokedAt = now;
            }

            if (access != null || tokens.Count > 0)
            {
                await _uow.SaveChangesAsync(userOrg.UserId);
            }
        }

        public async Task<bool> HasAccessAsync(UserAndOrganizationDto user, CancellationToken cancellationToken = default)
        {
            return await _accessUsers
                .AsNoTracking()
                .AnyAsync(access => access.OrganizationId == user.OrganizationId && access.UserId == user.UserId, cancellationToken);
        }
    }
}
