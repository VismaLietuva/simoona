using System.Collections.Generic;

namespace Shrooms.Contracts.DataTransferObjects.Wall.Posts
{
    public class NewPostDto : UserAndOrganizationDto
    {
        public string MessageBody { get; set; }

        public string SharedEventId { get; set; }

        public int? SharedVideoId { get; set; }

        public int WallId { get; set; }

        public IEnumerable<string> Images { get; set; }

        public IEnumerable<string> MentionedUserIds { get; set; }
    }
}
