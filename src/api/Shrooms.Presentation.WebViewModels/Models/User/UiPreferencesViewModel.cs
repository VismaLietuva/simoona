using System.ComponentModel.DataAnnotations;

namespace Shrooms.Presentation.WebViewModels.Models.User
{
    public class UiPreferencesViewModel
    {
        [StringLength(32)]
        public string Theme { get; set; }

        [StringLength(35)]
        public string Locale { get; set; }

        public bool? KudosCelebration { get; set; }
    }
}
