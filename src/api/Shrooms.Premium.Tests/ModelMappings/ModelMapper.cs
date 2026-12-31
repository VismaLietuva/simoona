using System;
using Shrooms.Presentation.ModelMappings.MapsterSetup;

namespace Shrooms.Premium.Tests.ModelMappings
{
    public static class ModelMapper
    {
        // The application's mapper. Mapster compiles each pair on first use, so the tests share one instance.
        private static readonly Lazy<MapsterMapper.IMapper> Mapper = new(() => new ShroomsMapper(MapsterConfiguration.Create()));

        public static MapsterMapper.IMapper Create()
        {
            return Mapper.Value;
        }
    }
}
