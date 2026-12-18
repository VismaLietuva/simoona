using System.ComponentModel.DataAnnotations;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.Presentation.WebViewModels.ServiceRequests
{
    public class ServiceRequestCoachDecisionViewModel
    {
        [Required]
        public int ServiceRequestId { get; set; }

        [EnumDataType(typeof(ServiceRequestCoachDecision))]
        public ServiceRequestCoachDecision? Decision { get; set; }
    }
}
