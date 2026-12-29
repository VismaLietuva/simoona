namespace Shrooms.Contracts.DataTransferObjects.Users
{
    /// <summary>The columns a notification email needs about its author or receiver.</summary>
    public class UserContactDto
    {
        public string Id { get; set; }

        public string FirstName { get; set; }

        public string LastName { get; set; }

        public string FullName => $"{FirstName} {LastName}";

        public string Email { get; set; }

        public string PictureId { get; set; }

        public int OrganizationId { get; set; }
    }
}
