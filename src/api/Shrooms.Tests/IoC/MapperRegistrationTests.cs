using MapsterMapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shrooms.IoC;
using Shrooms.Presentation.ModelMappings.MapsterSetup;

namespace Shrooms.Tests.IoC
{
    [TestFixture]
    public class MapperRegistrationTests
    {
        [Test]
        public void AddShrooms_RegistersTheApplicationsMapsterMapper_Once()
        {
            using var provider = new ServiceCollection().AddShrooms().BuildServiceProvider();

            var mapper = provider.GetRequiredService<IMapper>();

            Assert.That(mapper, Is.TypeOf<ShroomsMapper>());
            Assert.That(provider.GetRequiredService<IMapper>(), Is.SameAs(mapper));
            Assert.That(mapper.Config, Is.SameAs(provider.GetRequiredService<Mapster.TypeAdapterConfig>()));
        }
    }
}
