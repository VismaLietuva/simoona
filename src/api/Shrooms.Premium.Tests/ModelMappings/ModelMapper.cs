using System;
using AutoMapper;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using Shrooms.Premium.Presentation.ModelMappings.Profiles;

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

        // AutoMapper's, for the tests that check the AutoMapper profiles until they are deleted.
        public static IMapper CreateAutoMapper()
        {
            var configuration = new MapperConfiguration(cfg =>
            {
                cfg.AddProfile<OrganizationalStructureProfile>();
                cfg.AddProfile<ServiceRequestProfile>();
                cfg.AddProfile<CommitteeProfile>();
                cfg.AddProfile<GroupProfile>();
                cfg.AddProfile<KudosShopProfile>();
                cfg.AddProfile<LoyaltyKudosProfile>();
                cfg.AddProfile<EventsProfile>();
                cfg.AddProfile<VacationsProfile>();
                cfg.AddProfile<LotteryProfile>();
            });
            return configuration.CreateMapper();
        }
    }
}
