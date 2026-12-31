using Mapster;

namespace Shrooms.Presentation.ModelMappings.MapsterSetup
{
    /// <summary>
    /// The one Mapster configuration: <see cref="MapsterSettings"/> defaults plus every <see cref="IRegister"/> in
    /// <see cref="MappingAssemblies"/>. The application and the mapping tests both build it here.
    /// </summary>
    public static class MapsterConfiguration
    {
        public static TypeAdapterConfig Create()
        {
            var config = MapsterSettings.Create();
            config.Scan(MappingAssemblies.Load());
            return config;
        }
    }
}
