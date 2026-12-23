using System;

namespace Shrooms.Contracts.DataTransferObjects.Wall.Posts
{
    // What a wall post needs to show the video library item it shares, read for a whole
    // feed page at once (see ISharedVideoSummaryService).
    public class SharedVideoSummaryDto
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
