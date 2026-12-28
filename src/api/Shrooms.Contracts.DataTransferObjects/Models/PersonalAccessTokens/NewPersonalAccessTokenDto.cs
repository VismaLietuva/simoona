using System.ComponentModel.DataAnnotations;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Enums;

namespace Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens
{
    public class NewPersonalAccessTokenDto
    {
        [Required]
        [StringLength(PersonalAccessTokenConstants.MaxNameLength)]
        public string Name { get; set; }

        [EnumDataType(typeof(PersonalAccessTokenScope))]
        public PersonalAccessTokenScope Scope { get; set; } = PersonalAccessTokenScope.ReadOnly;

        public int ExpiresInDays { get; set; } = PersonalAccessTokenConstants.DefaultLifetimeInDays;
    }
}
