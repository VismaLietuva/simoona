using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssetArgsDto : UserAndOrganizationDto, IPageable
    {
        public int Page { get; set; }

        public int PageSize { get; set; }

        public string Search { get; set; }

        public string Sort { get; set; }

        public string Dir { get; set; }

        public int? StatusId { get; set; }

        public bool AwaitsConfirmation { get; set; }

        public int? CategoryId { get; set; }

        public int? LocationId { get; set; }

        public string AssignedUserId { get; set; }

        /// <summary>"expiring" for the next 90 days, "expired", or empty for all.</summary>
        public string Warranty { get; set; }
    }
}
