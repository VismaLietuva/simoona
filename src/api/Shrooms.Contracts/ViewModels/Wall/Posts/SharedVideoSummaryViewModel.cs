using System;

namespace Shrooms.Contracts.ViewModels.Wall.Posts
{
    // See SharedVideoSummaryDto.
    public class SharedVideoSummaryViewModel
    {
        public int Id { get; set; }

        public string Title { get; set; }

        public string Url { get; set; }

        public string Description { get; set; }

        public string PictureId { get; set; }

        public int? VideoTypeId { get; set; }

        public string VideoTypeTitle { get; set; }

        public DateOnly RecordedOn { get; set; }
    }
}
