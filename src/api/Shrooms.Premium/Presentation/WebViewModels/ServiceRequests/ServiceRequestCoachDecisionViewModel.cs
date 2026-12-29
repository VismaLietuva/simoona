using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.Presentation.WebViewModels.ServiceRequests
{
    public class ServiceRequestCoachDecisionViewModel
    {
        [Required]
        public int ServiceRequestId { get; set; }

        [EnumDataType(typeof(ServiceRequestCoachDecision))]
        [JsonProperty(Required = Required.AllowNull)]
        public ServiceRequestCoachDecision? Decision { get; set; }
    }
}
