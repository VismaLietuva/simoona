using System;
using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.DataLayer.EntityModels.Models
{
    /// <summary>
    /// Per-user settings, kept apart from AspNetUsers. Every user has exactly one
    /// row, keyed by the user's id. Settings the backend filters or formats with
    /// get a column; UI-only preferences live in the <see cref="Preferences"/>
    /// JSON document, one section per feature.
    /// <para>
    /// The migration backfills a row for every user and user creation adds one,
    /// but code still tolerates a missing row, one way for each kind of caller:
    /// readers include <c>Settings</c> and treat a missing row as the defaults
    /// (<c>Settings?.TimeZone</c>, null-safe projections; a missing time zone
    /// is <c>DataLayerConstants.DefaultTimeZone</c> everywhere); writers go
    /// through <c>ApplicationUser.GetOrCreateSettings()</c> and save with
    /// <c>SaveUserSettingsAsync</c>.
    /// </para>
    /// </summary>
    public class UserSettings : ITrackable
    {
        public const int MaxCultureCodeLength = 20;

        public const int MaxTimeZoneLength = 100;

        public UserSettings()
        {
            Created = DateTime.UtcNow;
            Modified = DateTime.UtcNow;
        }

        public string UserId { get; set; }

        public virtual ApplicationUser User { get; set; }

        public string CultureCode { get; set; }

        public string TimeZone { get; set; }

        public TimeSpan? DailyMailingHour { get; set; }

        public bool IsTutorialComplete { get; set; }

        /// <summary>
        /// JSON object with a section per feature, e.g.
        /// <c>{"widgets":[...],"sidebarFavorites":[...]}</c>.
        /// </summary>
        public string Preferences { get; set; }

        /// <summary>
        /// UTC time up to which the user has been shown the kudos they received
        /// ("while you were away"). Null until the user's first visit, which sets
        /// it without showing anything. A column and not a section of
        /// <see cref="Preferences"/>: the kudos log is filtered by it, and moving
        /// it does not rewrite the preferences document, so it cannot undo a
        /// preference saved at the same moment.
        /// </summary>
        public DateTime? KudosCelebratedAt { get; set; }

        public DateTime Created { get; set; }

        public string CreatedBy { get; set; }

        public DateTime Modified { get; set; }

        public string ModifiedBy { get; set; }
    }
}
