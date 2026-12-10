using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Domain.Services.PersonalAccessTokens
{
    /// <summary>Who a valid personal access token signs in as, and what the token allows.</summary>
    public class PersonalAccessTokenOwner
    {
        public PersonalAccessTokenOwner(ApplicationUser user, int tokenId, PersonalAccessTokenScope scope)
        {
            User = user;
            TokenId = tokenId;
            Scope = scope;
        }

        public ApplicationUser User { get; }

        public int TokenId { get; }

        public PersonalAccessTokenScope Scope { get; }
    }
}
