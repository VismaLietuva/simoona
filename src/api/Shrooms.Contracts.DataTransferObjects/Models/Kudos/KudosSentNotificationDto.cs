using System.Collections.Generic;

namespace Shrooms.Contracts.DataTransferObjects.Models.Kudos
{
    public class KudosSentNotificationDto
    {
        public int OrganizationId { get; set; }

        public string SenderFullName { get; set; }

        public IReadOnlyCollection<string> ReceiverIds { get; set; }

        public decimal PointsPerReceiver { get; set; }

        public string Comment { get; set; }
    }
}
