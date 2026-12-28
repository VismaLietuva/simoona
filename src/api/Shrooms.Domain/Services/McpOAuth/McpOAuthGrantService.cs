using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.PersonalAccessTokens;

namespace Shrooms.Domain.Services.McpOAuth
{
    public class McpOAuthGrantService : IMcpOAuthGrantService
    {
        private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(PersonalAccessTokenConstants.OAuthAccessTokenMinutes);
        private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(PersonalAccessTokenConstants.OAuthRefreshTokenDays);
        private static readonly TimeSpan MaxConnectionLifetime = TimeSpan.FromDays(PersonalAccessTokenConstants.OAuthMaxConnectionDays);
        private static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(PersonalAccessTokenConstants.OAuthRefreshReuseGraceSeconds);

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<PersonalAccessToken> _tokens;
        private readonly DbSet<ApplicationUser> _users;
        private readonly IMcpAccessService _mcpAccessService;
        private readonly ISystemClock _clock;

        public McpOAuthGrantService(IUnitOfWork2 uow, IMcpAccessService mcpAccessService, ISystemClock clock)
        {
            _uow = uow;
            _tokens = uow.GetDbSet<PersonalAccessToken>();
            _users = uow.GetDbSet<ApplicationUser>();
            _mcpAccessService = mcpAccessService;
            _clock = clock;
        }

        public async Task<McpOAuthGrantResult> IssueAsync(McpOAuthAuthorization authorization)
        {
            var codeKey = PersonalAccessTokenFormat.Hash(authorization.CodeId);
            var earlier = await _tokens.FirstOrDefaultAsync(token => token.AuthorizationCodeId == codeKey);
            if (earlier != null)
            {
                // RFC 6749 §4.1.2: a replayed code should revoke what the first redemption issued.
                if (earlier.RevokedAt == null)
                {
                    earlier.RevokedAt = _clock.UtcNow;
                    await _uow.SaveChangesAsync(false);
                }

                return McpOAuthGrantResult.InvalidGrant("The authorization code was already used.");
            }

            var user = await _users.FirstOrDefaultAsync(candidate =>
                candidate.Id == authorization.UserId && candidate.OrganizationId == authorization.OrganizationId);
            if (!await MayUseMcpAsync(user) || IsLockedOut(user))
            {
                return McpOAuthGrantResult.InvalidGrant("The user can no longer use the MCP server.");
            }

            if (!SessionStamp.Matches(authorization.SessionStamp, user.SecurityStamp))
            {
                return SignInChanged();
            }

            var now = _clock.UtcNow;
            var clientKey = PersonalAccessTokenFormat.Hash(authorization.ClientId);

            // One connection per app and user: connecting the same app again replaces the old connection.
            var previous = await _tokens
                .Where(token =>
                    token.Kind == PersonalAccessTokenKind.OAuth &&
                    token.OrganizationId == authorization.OrganizationId &&
                    token.UserId == authorization.UserId &&
                    token.ClientKey == clientKey &&
                    token.RevokedAt == null)
                .ToListAsync();
            foreach (var token in previous)
            {
                token.RevokedAt = now;
            }

            var accessToken = PersonalAccessTokenFormat.Create(authorization.TenantKey);
            var refreshToken = PersonalAccessTokenFormat.CreateRefreshToken(authorization.TenantKey);
            var connection = new PersonalAccessToken
            {
                OrganizationId = authorization.OrganizationId,
                UserId = authorization.UserId,
                Kind = PersonalAccessTokenKind.OAuth,
                Name = Truncate(authorization.ClientName, PersonalAccessTokenConstants.MaxNameLength) ?? "MCP client",
                Scope = authorization.Scope,
                TokenHash = PersonalAccessTokenFormat.Hash(accessToken),
                ExpiresAt = now + AccessTokenLifetime,
                RefreshTokenHash = PersonalAccessTokenFormat.Hash(refreshToken),
                RefreshExpiresAt = now + RefreshTokenLifetime,
                ClientKey = clientKey,
                AuthorizationCodeId = codeKey
            };
            _tokens.Add(connection);

            try
            {
                await _uow.SaveChangesAsync(authorization.UserId);
            }
            catch (DbUpdateException)
            {
                // Two redemptions raced; the unique index on AuthorizationCodeId let only one through.
                return McpOAuthGrantResult.InvalidGrant("The authorization code was already used.");
            }

            // A reset since the check above has already revoked the user's connections, without this one. Only
            // the column is read: a query for the user would return the instance loaded before the reset.
            var stampNow = await _users
                .Where(candidate => candidate.Id == authorization.UserId)
                .Select(candidate => candidate.SecurityStamp)
                .FirstOrDefaultAsync();
            if (!SessionStamp.Matches(authorization.SessionStamp, stampNow))
            {
                connection.RevokedAt = _clock.UtcNow;
                await _uow.SaveChangesAsync(false);
                return SignInChanged();
            }

            return McpOAuthGrantResult.Success(Tokens(accessToken, refreshToken, authorization.Scope));
        }

        public async Task<McpOAuthGrantResult> RefreshAsync(string refreshToken, string clientId)
        {
            if (!PersonalAccessTokenFormat.TryGetRefreshTokenTenant(refreshToken, out var tenantKey) || string.IsNullOrEmpty(clientId))
            {
                return McpOAuthGrantResult.InvalidGrant("The refresh token is not valid.");
            }

            var hash = PersonalAccessTokenFormat.Hash(refreshToken);
            var row = await _tokens.FirstOrDefaultAsync(token => token.Kind == PersonalAccessTokenKind.OAuth && token.RefreshTokenHash == hash);

            var now = _clock.UtcNow;
            if (row == null)
            {
                await RevokeOnReuseAsync(hash, now);
                return McpOAuthGrantResult.InvalidGrant("The refresh token is not valid.");
            }

            if (row.RevokedAt != null || row.RefreshExpiresAt == null || row.RefreshExpiresAt <= now)
            {
                return McpOAuthGrantResult.InvalidGrant("The refresh token is not valid.");
            }

            if (!string.Equals(row.ClientKey, PersonalAccessTokenFormat.Hash(clientId), StringComparison.Ordinal))
            {
                return McpOAuthGrantResult.InvalidGrant("The refresh token was issued to another client.");
            }

            var user = await _users.FirstOrDefaultAsync(candidate => candidate.Id == row.UserId && candidate.OrganizationId == row.OrganizationId);
            if (!await MayUseMcpAsync(user))
            {
                row.RevokedAt = now;
                await _uow.SaveChangesAsync(false);
                return McpOAuthGrantResult.InvalidGrant("The user can no longer use the MCP server.");
            }

            // Anyone who knows the username can cause a lockout with wrong passwords, and it ends by itself.
            if (IsLockedOut(user))
            {
                return McpOAuthGrantResult.TemporarilyUnavailable("The user is locked out for a short time. Try again later.");
            }

            var accessToken = PersonalAccessTokenFormat.Create(tenantKey);
            var newRefreshToken = PersonalAccessTokenFormat.CreateRefreshToken(tenantKey);

            // Sliding, but never past a year after the user approved the app.
            var connectionEnd = row.Created == default ? now + MaxConnectionLifetime : row.Created + MaxConnectionLifetime;
            var rotation = new Rotation(
                PersonalAccessTokenFormat.Hash(accessToken),
                now + AccessTokenLifetime,
                PersonalAccessTokenFormat.Hash(newRefreshToken),
                now + RefreshTokenLifetime < connectionEnd ? now + RefreshTokenLifetime : connectionEnd);
            if (!await TryRotateAsync(row, hash, rotation, now))
            {
                return McpOAuthGrantResult.InvalidGrant("The refresh token was just used by another request.");
            }

            return McpOAuthGrantResult.Success(Tokens(accessToken, newRefreshToken, row.Scope));
        }

        /// <summary>
        /// Stores the new pair only while the presented refresh token is still the current one. It is one
        /// statement, so of two refreshes at the same moment one wins and the other changes nothing, and a
        /// disconnect in between wins as well. A concurrency token on the entity would do the same but also
        /// make a disconnect fail when it meets a refresh. Virtual because the tests' in-memory database
        /// has no ExecuteUpdate.
        /// </summary>
        protected virtual async Task<bool> TryRotateAsync(PersonalAccessToken row, string presentedHash, Rotation rotation, DateTime now)
        {
            var updated = await _tokens
                .Where(token => token.Id == row.Id && token.RefreshTokenHash == presentedHash && token.RevokedAt == null)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(token => token.TokenHash, rotation.AccessTokenHash)
                    .SetProperty(token => token.ExpiresAt, rotation.AccessTokenExpiresAt)
                    .SetProperty(token => token.PreviousRefreshTokenHash, presentedHash)
                    .SetProperty(token => token.RefreshTokenHash, rotation.RefreshTokenHash)
                    .SetProperty(token => token.RefreshExpiresAt, rotation.RefreshExpiresAt)
                    .SetProperty(token => token.Modified, now)
                    .SetProperty(token => token.ModifiedBy, row.UserId));
            return updated == 1;
        }

        /// <summary>
        /// RFC 9700 §4.14.2: a refresh token that was already replaced came back, so the app and someone else
        /// both hold it. End the connection; the app signs in again. A quick repeat is the app retrying a
        /// refresh whose answer it lost, so it is only refused.
        /// </summary>
        private async Task RevokeOnReuseAsync(string hash, DateTime now)
        {
            var replaced = await _tokens.FirstOrDefaultAsync(token => token.Kind == PersonalAccessTokenKind.OAuth && token.PreviousRefreshTokenHash == hash);
            var replacedAt = replaced?.ExpiresAt - AccessTokenLifetime;
            if (replaced == null || replaced.RevokedAt != null || now - replacedAt <= ReuseGrace)
            {
                return;
            }

            replaced.RevokedAt = now;
            await _uow.SaveChangesAsync(false);
        }

        private bool IsLockedOut(ApplicationUser user)
        {
            return user.LockoutEnd.HasValue && user.LockoutEnd.Value.UtcDateTime > _clock.UtcNow;
        }

        /// <summary>False for good, unlike a lockout: the connection ends.</summary>
        private async Task<bool> MayUseMcpAsync(ApplicationUser user)
        {
            if (user == null || user.IsDeleted || !user.EmailConfirmed)
            {
                return false;
            }

            return await _mcpAccessService.HasAccessAsync(new UserAndOrganizationDto { UserId = user.Id, OrganizationId = user.OrganizationId });
        }

        private static McpOAuthGrantResult SignInChanged()
        {
            return McpOAuthGrantResult.InvalidGrant("The user's sign-in changed after the app was approved. Connect the app again.");
        }

        private static McpOAuthTokens Tokens(string accessToken, string refreshToken, PersonalAccessTokenScope scope)
        {
            return new McpOAuthTokens
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                ExpiresInSeconds = (int)AccessTokenLifetime.TotalSeconds,
                Scope = scope
            };
        }

        protected sealed record Rotation(string AccessTokenHash, DateTime AccessTokenExpiresAt, string RefreshTokenHash, DateTime RefreshExpiresAt);

        private static string Truncate(string value, int maxLength)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
        }
    }
}
