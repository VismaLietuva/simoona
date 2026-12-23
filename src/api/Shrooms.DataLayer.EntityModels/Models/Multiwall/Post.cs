using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Shrooms.Contracts.Constants;

namespace Shrooms.DataLayer.EntityModels.Models.Multiwall
{
    public class Post : LikeBaseModel
    {
        [StringLength(ValidationConstants.MaxPostMessageBodyLength)]
        public string MessageBody { get; set; }

        public DateTime LastActivity { get; set; }

        public DateTime LastEdit { get; set; }

        [ForeignKey("Author")]
        public string AuthorId { get; set; }

        public virtual ApplicationUser Author { get; set; }

        public virtual ICollection<Comment> Comments { get; set; }

        public ImageCollection Images { get; set; }

        public bool IsHidden { get; set; }

        public string SharedEventId { get; set; }

        // A video library item shared to the wall. No foreign key: videos are soft-deleted, and a
        // post about a removed video simply stops showing its card.
        public int? SharedVideoId { get; set; }

        [ForeignKey("Wall")]
        public int WallId { get; set; }

        public Wall Wall { get; set; }
    }
}
