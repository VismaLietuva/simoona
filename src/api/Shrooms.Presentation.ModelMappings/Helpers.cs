using Mapster;
using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Presentation.ModelMappings
{
    internal static class Helpers
    {
        public static TypeAdapterSetter<TSrc, TDest> IgnoreUserOrgDto<TSrc, TDest>(this TypeAdapterSetter<TSrc, TDest> setter)
            where TDest : UserAndOrganizationDto
        {
            return setter.Ignore(x => x.OrganizationId, x => x.UserId);
        }
    }
}
