using Shrooms.Premium.Constants;
using System;
using System.Collections.Generic;

namespace Shrooms.Premium.Presentation.WebViewModels.Events
{
    public class EventListItemViewModel
    {
        public Guid Id { get; set; }

        public string Name { get; set; }

        public string ImageName { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime EndDate { get; set; }

        public DateTime RegistrationDeadlineDate { get; set; }

        public IList<string> OfficeIds { get; set; }

        public bool IsPinned { get; set; }

        public string Place { get; set; }

        public int MaxParticipants { get; set; }

        public int MaxVirtualParticipants { get; set; }

        public int ParticipantsCount { get; set; }

        public int VirtualParticipantsCount { get; set; }

        public bool IsFull { get; set; }

        public bool IsCreator { get; set; }

        public AttendingStatus ParticipatingStatus { get; set; }

        public int MaxChoices { get; set; }

        public bool IsCancelled { get; set; }
    }
}
