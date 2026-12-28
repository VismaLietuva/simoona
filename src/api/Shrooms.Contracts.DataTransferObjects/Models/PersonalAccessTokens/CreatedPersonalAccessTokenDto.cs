namespace Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens
{
    /// <summary>Returned once, right after creation: the only time the token itself is shown.</summary>
    public class CreatedPersonalAccessTokenDto : PersonalAccessTokenDto
    {
        public string Token { get; set; }
    }
}
