using System.ComponentModel.DataAnnotations;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Presentation.WebViewModels.Inventory
{
    public class InventoryAssetListingViewModel
    {
        [Range(1, int.MaxValue)]
        public int Page { get; set; } = 1;

        [Range(1, 500)]
        public int PageSize { get; set; } = 50;

        [StringLength(200)]
        public string S { get; set; }

        public string Sort { get; set; }

        public string Dir { get; set; }

        public int? StatusId { get; set; }

        public bool AwaitsConfirmation { get; set; }

        public int? CategoryId { get; set; }

        public int? LocationId { get; set; }

        public string UserId { get; set; }

        public string Warranty { get; set; }

        public InventoryAssetArgsDto ToArgs(UserAndOrganizationDto userOrg)
        {
            return new InventoryAssetArgsDto
            {
                UserId = userOrg.UserId,
                OrganizationId = userOrg.OrganizationId,
                Page = Page,
                PageSize = PageSize,
                Search = S,
                Sort = Sort,
                Dir = Dir,
                StatusId = StatusId,
                AwaitsConfirmation = AwaitsConfirmation,
                CategoryId = CategoryId,
                LocationId = LocationId,
                AssignedUserId = UserId,
                Warranty = Warranty
            };
        }
    }
}
