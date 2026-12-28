using Microsoft.AspNetCore.Identity;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models.Badges;
using Shrooms.DataLayer.EntityModels.Models.Books;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Shrooms.DataLayer.EntityModels.Models
{
    public class ApplicationUser : IdentityUser, ISoftDelete, ITrackable, IOrganization
    {
        public const int MaxPasswordLength = 100;

        public const int MinPasswordLength = 6;

        public ApplicationUser()
        {
            Created = DateTime.UtcNow;
            Modified = DateTime.UtcNow;
        }

        public string FirstName { get; set; }

        public string LastName { get; set; }

        [NotMapped]
        public string FullName => $"{FirstName} {LastName}";

        public string Bio { get; set; }

        public DateTime? EmploymentDate { get; set; }

        public DateTime? BirthDay { get; set; }

        public int? WorkingHoursId { get; set; }

        public virtual WorkingHours WorkingHours { get; set; }

        public bool IsAbsent { get; set; }

        public bool IsAnonymized { get; set; }

        public string AbsentComment { get; set; }

        public decimal TotalKudos { get; set; }

        public decimal RemainingKudos { get; set; }

        public int SittingPlacesChanged { get; set; }

        public decimal SpentKudos { get; set; }

        [ForeignKey(nameof(Room))]
        public int? RoomId { get; set; }

        public virtual Room Room { get; set; }

        public string PictureId { get; set; }

        [ForeignKey(nameof(QualificationLevel))]
        public int? QualificationLevelId { get; set; }

        public virtual QualificationLevel QualificationLevel { get; set; }

        public string ManagerId { get; set; }

        [ForeignKey(nameof(ManagerId))]
        public virtual ApplicationUser Manager { get; set; }

        public virtual ICollection<ApplicationUser> ManagedUsers { get; set; }

        public virtual ICollection<Committee.Committee> Committees { get; set; }

        [InverseProperty(nameof(Committee.Committee.Leads))]
        public virtual ICollection<Committee.Committee> LeadingCommittees { get; set; }

        [InverseProperty(nameof(Committee.Committee.Delegates))]
        public virtual ICollection<Committee.Committee> DelegatingCommittees { get; set; }

        public int OrganizationId { get; set; }

        public virtual Organization Organization { get; set; }

        public bool IsOwner { get; set; }

        public DateTime Created { get; set; }

        public string CreatedBy { get; set; }

        public DateTime Modified { get; set; }

        public string ModifiedBy { get; set; }

        public bool IsDeleted { get; set; }

        public DateTime? Deactivated { get; set; }

        public string DeactivatedBy { get; set; }

        public DateTime? LastSignIn { get; set; }

        public virtual ICollection<Exam> Exams { get; set; }

        public virtual ICollection<Certificate> Certificates { get; set; }

        public virtual ICollection<Skill> Skills { get; set; }

        public virtual ICollection<Book> Books { get; set; }

        public virtual ICollection<BookLog> BookLogs { get; set; }

        public virtual ICollection<BadgeLog> BadgeLogs { get; set; }

        public virtual ICollection<Event> Events { get; set; }

        public virtual ICollection<WallMember> WallUsers { get; set; }

        public virtual ICollection<ServiceRequestCategory> ServiceRequestCategoriesAssigned { get; set; }

        public double? VacationTotalTime { get; set; }

        public double? VacationUsedTime { get; set; }

        public double? VacationUnusedTime { get; set; }

        public DateTime? VacationLastTimeUpdated { get; set; }

        public bool IsManagingDirector { get; set; }

        public virtual ICollection<Project> Projects { get; set; }

        public virtual ICollection<Project> OwnedProjects { get; set; }

        public int? JobPositionId { get; set; }

        [ForeignKey(nameof(JobPositionId))]
        public virtual JobPosition JobPosition { get; set; }

        [InverseProperty(nameof(BlacklistUser.User))]
        public virtual ICollection<BlacklistUser> BlacklistEntries { get; set; }

        [NotMapped]
        public bool UserWasPreviouslyBlacklisted
        {
            get
            {
                return BlacklistEntries != null && BlacklistEntries.Any(entry => entry.Status != BlacklistStatus.Active);
            }
        }

        public virtual ICollection<NotificationUser> NotificationUsers { get; set; }

        public virtual NotificationsSettings NotificationsSettings { get; set; }

        public virtual UserSettings Settings { get; set; }

        /// <summary>
        /// The pre-migration copy of <see cref="UserSettings.Preferences"/>, kept until a
        /// later migration drops the column. Nothing reads it; anonymization clears it.
        /// </summary>
        [Obsolete("Moved to UserSettings.Preferences. Only anonymization may write it, to clear it.")]
        public string WallWidgetPreferences { get; set; }

        public string GoogleEmail { get; set; }

        public string FacebookEmail { get; set; }

        public string MicrosoftEmail { get; set; }

        [NotMapped]
        public int YearsEmployed
        {
            get
            {
                var now = DateTime.UtcNow;
                EmploymentDate ??= now;

                var employmentYears = now.Year - EmploymentDate.Value.Year;
                if (now < EmploymentDate.Value.AddYears(employmentYears))
                {
                    employmentYears = employmentYears >= 1 ? employmentYears - 1 : employmentYears;
                }

                return employmentYears;
            }
        }

        /// <summary>
        /// Returns the user's settings, adding the row when there is none yet.
        /// Include <see cref="Settings"/> when loading the user: an existing row that
        /// was not loaded would be added a second time and fail on save.
        /// </summary>
        public UserSettings GetOrCreateSettings()
        {
            return Settings ??= new UserSettings();
        }

        public void ReceiveKudos(KudosLog log)
        {
            RemainingKudos = Math.Round(RemainingKudos + log.Points, MidpointRounding.AwayFromZero);
            TotalKudos = Math.Round(TotalKudos + log.Points, MidpointRounding.AwayFromZero);
            Modified = DateTime.UtcNow;
        }
    }
}
