using System;
using System.Collections.Generic;

namespace Shrooms.Presentation.WebViewModels.Models.Users.Kudos
{
    public class KudosCelebrationViewModel
    {
        public IEnumerable<KudosUserLogViewModel> Entries { get; set; }

        public decimal Points { get; set; }

        public DateTime AsOf { get; set; }

        public bool IsFirstVisit { get; set; }
    }
}
