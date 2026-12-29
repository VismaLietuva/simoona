using System;
using System.Collections.Generic;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.Enums;

namespace Shrooms.Contracts.DataTransferObjects.Wall.Posts
{
    public class PostDto
    {
        public int Id { get; set; }

        public string MessageBody { get; set; }

        public DateTime Created { get; set; }

        public bool IsLiked { get; set; }

        public IEnumerable<string> Images { get; set; }

        public UserDto Author { get; set; }

        public string SharedEventId { get; set; }

        // Null when the post shares no event, the event is gone, or the viewer cannot see events.
        public SharedEventSummaryDto SharedEvent { get; set; }

        public int? SharedVideoId { get; set; }

        // Null when the post shares no video, the video is gone, or the viewer cannot open the video library.
        public SharedVideoSummaryDto SharedVideo { get; set; }

        public IEnumerable<CommentDto> Comments { get; set; }

        public IEnumerable<LikeDto> Likes { get; set; }

        public int WallId { get; set; }

        public string WallName { get; set; }

        public WallType WallType { get; set; }

        // Set only for posts on an event wall, so clients can link to the event
        // instead of the wall (event walls have no wall page).
        public Guid? EventId { get; set; }

        public DateTime LastActivity { get; set; }

        public bool CanModerate { get; set; }

        public bool IsEdited { get; set; }

        public bool IsHidden { get; set; }

        public DateTime Modified { get; set; }

        public DateTime LastEdit { get; set; }

        public bool IsWatched { get; set; }
    }
}
