using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Premium.Domain.Services.TimeRegistration
{
    public interface ITimeAuditService
    {
        Task<FileExportDto> ExportUsersAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<FileExportDto> ExportApproversAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<FileExportDto> ExportLeaversAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);
    }
}
