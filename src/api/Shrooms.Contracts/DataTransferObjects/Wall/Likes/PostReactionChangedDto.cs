namespace Shrooms.Contracts.DataTransferObjects.Wall.Likes
{
    /// <summary>The post whose reactions changed, on the post itself or on one of its comments.</summary>
    public class PostReactionChangedDto
    {
        public int WallId { get; set; }

        public int PostId { get; set; }
    }
}
