using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.McpAccess;

namespace Shrooms.Domain.Services.PersonalAccessTokens
{
    public class PersonalAccessTokenService : IPersonalAccessTokenService
    {
        /// <summary>LastUsedAt is for the owner's list, so a write every few minutes is precise enough.</summary>
        private static readonly TimeSpan LastUsedResolution = TimeSpan.FromMinutes(5);

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<PersonalAccessToken> _tokens;
        private readonly IMcpAccessService _mcpAccessService;
        private readonly ISystemClock _clock;

        public PersonalAccessTokenService(IUnitOfWork2 uow, IMcpAccessService mcpAccessService, ISystemClock clock)
        {
            _uow = uow;
            _tokens = uow.GetDbSet<PersonalAccessToken>();
            _mcpAccessService = mcpAccessService;
            _clock = clock;
        }

        public async Task<IEnumerable<PersonalAccessTokenDto>> GetAllAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            return await _tokens
                .AsNoTracking()
                .Where(token => token.OrganizationId == userOrg.OrganizationId && token.UserId == userOrg.UserId)
                .OrderByDescending(token => token.Created)
                .Select(token => new PersonalAccessTokenDto
                {
                    Id = token.Id,
                    Name = token.Name,
                    Scope = token.Scope,
                    Kind = token.Kind,
                    Created = token.Created,

                    // An OAuth connection lasts as long as its refresh token; its access token renews hourly.
                    ExpiresAt = token.Kind == PersonalAccessTokenKind.OAuth && token.RefreshExpiresAt != null ? token.RefreshExpiresAt.Value : token.ExpiresAt,
                    LastUsedAt = token.LastUsedAt,
                    RevokedAt = token.RevokedAt
                })
                .ToListAsync(cancellationToken);
        }

        public async Task<CreatedPersonalAccessTokenDto> CreateAsync(NewPersonalAccessTokenDto input, string tenantKey, UserAndOrganizationDto userOrg)
        {
            if (!await _mcpAccessService.HasAccessAsync(userOrg))
            {
                throw new ValidationException(ErrorCodes.McpAccessNotGranted, "An administrator has not given this user MCP access");
            }

            if (input.ExpiresInDays < PersonalAccessTokenConstants.MinLifetimeInDays ||
                input.ExpiresInDays > PersonalAccessTokenConstants.MaxLifetimeInDays)
            {
                throw new ValidationException(
                    ErrorCodes.PersonalAccessTokenInvalidExpiry,
                    $"A token must expire in {PersonalAccessTokenConstants.MinLifetimeInDays} to {PersonalAccessTokenConstants.MaxLifetimeInDays} days");
            }

            var now = _clock.UtcNow;
            var activeTokens = await _tokens.CountAsync(token =>
                token.OrganizationId == userOrg.OrganizationId &&
                token.UserId == userOrg.UserId &&
                token.RevokedAt == null &&
                token.Kind == PersonalAccessTokenKind.Personal &&
                token.ExpiresAt > now);

            if (activeTokens >= PersonalAccessTokenConstants.MaxActiveTokensPerUser)
            {
                throw new ValidationException(
                    ErrorCodes.PersonalAccessTokenLimitReached,
                    $"A user can have at most {PersonalAccessTokenConstants.MaxActiveTokensPerUser} active tokens; revoke one first");
            }

            var secret = PersonalAccessTokenFormat.Create(tenantKey);
            var created = new PersonalAccessToken
            {
                OrganizationId = userOrg.OrganizationId,
                UserId = userOrg.UserId,
                Name = input.Name.Trim(),
                Scope = input.Scope,
                TokenHash = PersonalAccessTokenFormat.Hash(secret),
                ExpiresAt = now.AddDays(input.ExpiresInDays)
            };

            _tokens.Add(created);
            await _uow.SaveChangesAsync(userOrg.UserId);

            return new CreatedPersonalAccessTokenDto
            {
                Id = created.Id,
                Name = created.Name,
                Scope = created.Scope,
                Created = created.Created,
                ExpiresAt = created.ExpiresAt,
                Token = secret
            };
        }

        public async Task RevokeAsync(int id, UserAndOrganizationDto userOrg)
        {
            var token = await _tokens.FirstOrDefaultAsync(row =>
                row.Id == id &&
                row.OrganizationId == userOrg.OrganizationId &&
                row.UserId == userOrg.UserId);

            if (token == null)
            {
                throw new ValidationException(ErrorCodes.PersonalAccessTokenNotFound, "Token not found");
            }

            if (token.RevokedAt != null)
            {
                return;
            }

            token.RevokedAt = _clock.UtcNow;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task RevokeAllAsync(UserAndOrganizationDto userOrg)
        {
            var active = await _tokens
                .Where(token => token.OrganizationId == userOrg.OrganizationId && token.UserId == userOrg.UserId && token.RevokedAt == null)
                .ToListAsync();
            if (active.Count == 0)
            {
                return;
            }

            foreach (var token in active)
            {
                token.RevokedAt = _clock.UtcNow;
            }

            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<PersonalAccessTokenOwner> AuthenticateAsync(string token, CancellationToken cancellationToken = default)
        {
            if (!PersonalAccessTokenFormat.TryGetTenant(token, out _))
            {
                return null;
            }

            var hash = PersonalAccessTokenFormat.Hash(token);
            var row = await _tokens
                .Include(candidate => candidate.User)
                .FirstOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);

            var now = _clock.UtcNow;
            if (row == null || row.RevokedAt != null || row.ExpiresAt <= now)
            {
                return null;
            }

            var user = row.User;
            if (user == null ||
                user.IsDeleted ||
                !user.EmailConfirmed ||
                user.OrganizationId != row.OrganizationId ||
                (user.LockoutEnd.HasValue && user.LockoutEnd.Value.UtcDateTime > now))
            {
                return null;
            }

            // Taking the owner off the Organization tab's MCP access list stops their tokens at once.
            var owner = new UserAndOrganizationDto { UserId = user.Id, OrganizationId = user.OrganizationId };
            if (!await _mcpAccessService.HasAccessAsync(owner, cancellationToken))
            {
                return null;
            }

            if (row.LastUsedAt == null || now - row.LastUsedAt.Value >= LastUsedResolution)
            {
                row.LastUsedAt = now;

                // Not the caller's edit: leave Modified and ModifiedBy alone.
                await _uow.SaveChangesAsync(false);
            }

            return new PersonalAccessTokenOwner(user, row.Id, row.Scope);
        }
    }
}
