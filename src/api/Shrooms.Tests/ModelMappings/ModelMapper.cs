using System;
using AutoMapper;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using Shrooms.Presentation.ModelMappings.Profiles;

namespace Shrooms.Tests.ModelMappings
{
    public class ModelMapper
    {
        // The application's mapper. Mapster compiles each pair on first use, so the tests share one instance.
        private static readonly Lazy<MapsterMapper.IMapper> Mapper = new(() => new ShroomsMapper(MapsterConfiguration.Create()));

        public static MapsterMapper.IMapper Create()
        {
            return Mapper.Value;
        }

        // AutoMapper's, for the tests that check the AutoMapper profiles until they are deleted.
        public static IMapper CreateAutoMapper()
        {
            Action<IMapperConfigurationExpression> mappings = cfg =>
            {
                cfg.AddProfile<Posts>();
                cfg.AddProfile<KudosBasket>();
                cfg.AddProfile<Kudos>();
                cfg.AddProfile<Birthdays>();
                cfg.AddProfile<Comments>();
                cfg.AddProfile<Users>();
                cfg.AddProfile<Walls>();
                cfg.AddProfile<Other>();
                cfg.AddProfile<ExternalLinks>();
                cfg.AddProfile<Monitors>();
                cfg.AddProfile<Roles>();
                cfg.AddProfile<Permissions>();
                cfg.AddProfile<Projects>();
                cfg.AddProfile<Jobs>();
                cfg.AddProfile<Notifications>();
                cfg.AddProfile<Likes>();
                cfg.AddProfile<VacationPages>();
                cfg.AddProfile<FilterPresets>();
                cfg.AddProfile<BlacklistUsers>();
                cfg.AddProfile<Employees>();
                cfg.AddProfile<Emojis>();
                cfg.AddProfile<VideoLibrary>();
            };

            var configuration = new MapperConfiguration(mappings);
            return configuration.CreateMapper();
        }
    }
}