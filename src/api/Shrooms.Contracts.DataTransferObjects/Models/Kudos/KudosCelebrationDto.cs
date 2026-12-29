using System;
using System.Collections.Generic;

namespace Shrooms.Contracts.DataTransferObjects.Models.Kudos
{
    public class KudosCelebrationDto
    {
        /// <summary>
        /// The newest kudos the user has not been shown yet, at most
        /// <c>KudosCelebrationService.MaxEntries</c> of them.
        /// </summary>
        public IReadOnlyCollection<KudosUserLogDto> Entries { get; set; } = Array.Empty<KudosUserLogDto>();

        /// <summary>
        /// The points of everything that arrived, which can be more than <see cref="Entries"/> adds up to.
        /// </summary>
        public decimal Points { get; set; }

        /// <summary>
        /// UTC time this read covers, a few seconds before it was made
        /// (<c>KudosCelebrationService.SaveAllowance</c>). Nothing approved after it is in
        /// <see cref="Entries"/>, so it is the value to mark as seen once they have been shown.
        /// </summary>
        public DateTime AsOf { get; set; }

        /// <summary>
        /// True when the user has never been here: there is nothing to show, and
        /// marking <see cref="AsOf"/> as seen starts the celebration from now.
        /// </summary>
        public bool IsFirstVisit { get; set; }
    }
}
