using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Extensions;
using Shrooms.Domain.Services.UserPreferences;

namespace Shrooms.Domain.Services.Kudos
{
    /// <summary>
    /// "While you were away": the kudos a user received since they were last shown
    /// any. How far the user has been shown is <c>UserSettings.KudosCelebratedAt</c>,
    /// so it is one answer for every browser and device of the user.
    /// <para>
    /// A kudos counts from the moment it is approved, not from when it was sent: one
    /// that waits for approval reaches its receiver only then. That moment is
    /// <c>KudosLog.Modified</c>. <c>KudosLog.Approve</c> sets it, a kudos approved on
    /// creation has it equal to <c>Created</c>, and nothing changes an approved
    /// kudos afterwards except reactions, which leave it alone
    /// (<c>KudosLogApprovalTimeTests</c>). Code that starts editing approved kudos
    /// has to keep it that way, or give the approval a column of its own.
    /// </para>
    /// </summary>
    public class KudosCelebrationService : IKudosCelebrationService
    {
        // Enough to feel like a haul, few enough to read in one screen.
        public const int MaxEntries = 5;

        // A kudos gets its approval time just before it is saved. A read in between
        // cannot see it, and marking that read as seen would skip it for good. So a
        // read stops this far short of the present, well over what a save takes, and
        // leaves anything newer for the next one.
        public static readonly TimeSpan SaveAllowance = TimeSpan.FromSeconds(10);

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<UserSettings> _userSettingsDbSet;
        private readonly DbSet<KudosLog> _kudosLogsDbSet;

        public KudosCelebrationService(IUnitOfWork2 uow)
        {
            _uow = uow;
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _userSettingsDbSet = uow.GetDbSet<UserSettings>();
            _kudosLogsDbSet = uow.GetDbSet<KudosLog>();
        }

        public async Task<KudosCelebrationDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var asOf = DateTime.UtcNow - SaveAllowance;
            var nothing = new KudosCelebrationDto { AsOf = asOf };

            var stored = await _usersDbSet
                .Where(user => user.Id == userOrg.UserId && user.OrganizationId == userOrg.OrganizationId)
                .Select(user => new { user.Settings.KudosCelebratedAt, user.Settings.Preferences })
                .FirstOrDefaultAsync(cancellationToken);

            // Opt-out: only a saved "off" disables it. While it is off the marker stays
            // where it was; switching it back on moves it (UiPreferencesService).
            if (stored == null || UserPreferencesDocument.GetFlag(stored.Preferences, UserPreferencesDocument.KudosCelebrationSection) == false)
            {
                return nothing;
            }

            if (stored.KudosCelebratedAt == null)
            {
                nothing.IsFirstVisit = true;

                return nothing;
            }

            var seenAt = stored.KudosCelebratedAt.Value;

            // Recognition from a colleague, and nothing else. Minus is a deduction,
            // Refund is the user's own points coming back, Welcome comes from the system.
            // Bounded above by asOf, so marking asOf as seen covers exactly what is returned.
            var fresh = _kudosLogsDbSet.Where(log =>
                log.EmployeeId == userOrg.UserId &&
                log.OrganizationId == userOrg.OrganizationId &&
                log.Status == KudosStatus.Approved &&
                (log.KudosSystemType == KudosTypeEnum.Ordinary || log.KudosSystemType == KudosTypeEnum.Send) &&
                log.Modified > seenAt &&
                log.Modified <= asOf);

            var entries = await (from log in fresh
                                 from sender in _usersDbSet.Where(user => user.Id == log.CreatedBy).DefaultIfEmpty()
                                 orderby log.Modified descending, log.Id descending
                                 select new KudosUserLogDto
                                 {
                                     Id = log.Id,
                                     Comment = log.Comments,
                                     IsCommentHidden = log.IsCommentHidden,
                                     Created = log.Created,
                                     Multiplier = log.MultiplyBy,
                                     Points = log.Points,
                                     Status = log.Status.ToString(),
                                     PictureId = log.PictureId,
                                     KudosBasketId = log.KudosBasketId,
                                     Type = new KudosLogTypeDto
                                     {
                                         Name = log.KudosTypeName,
                                         Value = log.KudosTypeValue,
                                         Type = log.KudosSystemType
                                     },
                                     Sender = new KudosLogUserDto
                                     {
                                         FullName = sender == null ? string.Empty : sender.FirstName + " " + sender.LastName,
                                         Id = sender == null ? string.Empty : log.CreatedBy,
                                         PictureId = sender == null ? null : sender.PictureId
                                     }
                                 })
                .Take(MaxEntries)
                .ToListAsync(cancellationToken);

            if (entries.Count == 0)
            {
                return nothing;
            }

            // Everything that arrived, not only the entries that fit. Left unrounded:
            // the client shows whole kudos and rounds the total once.
            var points = await fresh.SumAsync(log => log.Points, cancellationToken);

            return new KudosCelebrationDto { Entries = entries, Points = points, AsOf = asOf };
        }

        public async Task MarkSeenAsync(DateTime seenAt, UserAndOrganizationDto userOrg)
        {
            // What the client sends back is the AsOf it was given. A later time would
            // skip kudos nobody has shown yet, so it is held to the present.
            var now = DateTime.UtcNow;
            seenAt = ToUtc(seenAt);

            if (seenAt > now)
            {
                seenAt = now;
            }

            // Forward only, and decided by the database in one statement: a second tab, or
            // a request that arrives late, cannot bring back kudos that were already shown.
            var moved = await _userSettingsDbSet
                .Where(settings =>
                    settings.UserId == userOrg.UserId &&
                    settings.User.OrganizationId == userOrg.OrganizationId &&
                    (settings.KudosCelebratedAt == null || settings.KudosCelebratedAt < seenAt))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(settings => settings.KudosCelebratedAt, seenAt)
                    .SetProperty(settings => settings.Modified, now)
                    .SetProperty(settings => settings.ModifiedBy, userOrg.UserId));

            if (moved > 0)
            {
                return;
            }

            // Already at a later moment, or there is no settings row yet.
            var user = await _usersDbSet
                .Include(u => u.Settings)
                .FirstOrDefaultAsync(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId);

            if (user == null)
            {
                throw new ValidationException(ErrorCodes.UserNotFound, "User not found");
            }

            if (user.Settings != null)
            {
                return;
            }

            user.GetOrCreateSettings().KudosCelebratedAt = seenAt;

            await _uow.SaveUserSettingsAsync(userOrg.UserId);
        }

        // The API writes UTC times without a zone, so one read back without a zone is UTC too.
        private static DateTime ToUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }
}
