using System.Collections.Generic;

namespace Shrooms.Presentation.WebViewModels.Models.AccountModels
{
    public class LoggedInUserInfoViewModel : ExternalUserInfoViewModel
    {
        public bool Impersonated { get; set; }

        public object OrganizationId { get; set; }

        public object OrganizationName { get; set; }

        public IEnumerable<string> Permissions { get; set; }

        public IList<string> Roles { get; set; }

        public string UserId { get; set; }

        public string UserName { get; set; }

        public string FullName { get; set; }

        public string CultureCode { get; set; }

        public string TimeZone { get; set; }

        public string PictureId { get; set; }

        /// <summary>"ReadOnly" or "ReadWrite" when the caller signed in with a personal access token, otherwise null.</summary>
        public string PersonalAccessTokenScope { get; set; }
    }
}
