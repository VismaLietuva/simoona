using System;
using System.ComponentModel.DataAnnotations;

namespace Shrooms.Presentation.WebViewModels.Models.Users.Kudos
{
    public class KudosCelebrationSeenViewModel
    {
        /// <summary>
        /// The <c>asOf</c> of the celebration that was shown.
        /// </summary>
        [Required]
        public DateTime? SeenAt { get; set; }
    }
}
