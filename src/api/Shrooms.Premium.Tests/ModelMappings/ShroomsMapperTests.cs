using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AutoMapper;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Committee;
using Shrooms.Premium.DataTransferObjects.Models.Committees;
using Shrooms.Presentation.ModelMappings;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using Shrooms.Presentation.WebViewModels.Models.Users.Kudos;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// What the application's IMapper returns at the root of a call, against what AutoMapper returned there: the cases the
    /// parity gate does not reach, since it maps non-null sources through the non-generic API.
    /// </summary>
    [TestFixture]
    public class ShroomsMapperTests
    {
        private static readonly Lazy<(IMapper AutoMapper, MapsterMapper.IMapper Mapster)> Mappers = new(() => (
            new MapperConfiguration(cfg => cfg.AddMaps(MappingAssemblies.Names)).CreateMapper(),
            new ShroomsMapper(MapsterConfiguration.Create())));

        private static IEnumerable<TestCaseData> RootCalls()
        {
            yield return Call("null to IEnumerable", m => m.Map<IEnumerable<KudosTypeViewModel>>(null), m => m.Map<IEnumerable<KudosTypeViewModel>>(null));
            yield return Call("null to IEnumerable, both types given",
                m => m.Map<IEnumerable<KudosTypeDto>, IEnumerable<KudosTypeViewModel>>(null),
                m => m.Map<IEnumerable<KudosTypeDto>, IEnumerable<KudosTypeViewModel>>(null));
            yield return Call("null to ICollection", m => m.Map<ICollection<KudosTypeViewModel>>(null), m => m.Map<ICollection<KudosTypeViewModel>>(null));
            yield return Call("null to IList", m => m.Map<IList<KudosTypeViewModel>>(null), m => m.Map<IList<KudosTypeViewModel>>(null));
            yield return Call("null to IReadOnlyList", m => m.Map<IReadOnlyList<KudosTypeViewModel>>(null), m => m.Map<IReadOnlyList<KudosTypeViewModel>>(null));
            yield return Call("null to IReadOnlyCollection", m => m.Map<IReadOnlyCollection<KudosTypeViewModel>>(null), m => m.Map<IReadOnlyCollection<KudosTypeViewModel>>(null));
            yield return Call("null to List", m => m.Map<List<KudosTypeViewModel>>(null), m => m.Map<List<KudosTypeViewModel>>(null));
            yield return Call("null to array", m => m.Map<KudosTypeViewModel[]>(null), m => m.Map<KudosTypeViewModel[]>(null));
            yield return Call("null to HashSet", m => m.Map<HashSet<KudosTypeViewModel>>(null), m => m.Map<HashSet<KudosTypeViewModel>>(null));
            yield return Call("null to ISet", m => m.Map<ISet<KudosTypeViewModel>>(null), m => m.Map<ISet<KudosTypeViewModel>>(null));
            yield return Call("null to Dictionary", m => m.Map<Dictionary<string, int>>(null), m => m.Map<Dictionary<string, int>>(null));
            yield return Call("null to IDictionary", m => m.Map<IDictionary<string, int>>(null), m => m.Map<IDictionary<string, int>>(null));
            yield return Call("null to string", m => m.Map<string>(null), m => m.Map<string>(null));
            yield return Call("null to an object", m => m.Map<Committee>(null), m => m.Map<Committee>(null));
            yield return Call("null to an object, both types given", m => m.Map<CommitteePostDto, Committee>(null), m => m.Map<CommitteePostDto, Committee>(null));
            yield return Call("null to a collection, non-generic", m => m.Map(null, typeof(KudosTypeDto[]), typeof(List<KudosTypeViewModel>)), m => m.Map(null, typeof(KudosTypeDto[]), typeof(List<KudosTypeViewModel>)));
            yield return Call("a list", m => m.Map<List<KudosTypeViewModel>>(Kudos()), m => m.Map<List<KudosTypeViewModel>>(Kudos()));
            yield return Call("a lazy sequence to IEnumerable", m => m.Map<IEnumerable<KudosTypeViewModel>>(Kudos().Select(k => k)), m => m.Map<IEnumerable<KudosTypeViewModel>>(Kudos().Select(k => k)));
            yield return Call("an object onto no destination", m => m.Map(new CommitteePostDto { Name = "new" }, (Committee)null), m => m.Map(new CommitteePostDto { Name = "new" }, (Committee)null));
        }

        [TestCaseSource(nameof(RootCalls))]
        public void MapsTheRootOfACallLikeAutoMapper(Func<IMapper, object> autoMapper, Func<MapsterMapper.IMapper, object> mapster)
        {
            Assert.That(Shape(mapster(Mappers.Value.Mapster)), Is.EqualTo(Shape(autoMapper(Mappers.Value.AutoMapper))));
        }

        [Test]
        public void ReturnsTheDestinationUntouched_ForANullSourceMappedOntoIt()
        {
            var forAutoMapper = new Committee { Name = "old" };
            var forMapster = new Committee { Name = "old" };

            var expected = Mappers.Value.AutoMapper.Map((CommitteePostDto)null, forAutoMapper);
            var actual = Mappers.Value.Mapster.Map((CommitteePostDto)null, forMapster);
            var actualNonGeneric = Mappers.Value.Mapster.Map(null, forMapster, typeof(CommitteePostDto), typeof(Committee));

            Assert.That(expected, Is.SameAs(forAutoMapper));
            Assert.That(forAutoMapper.Name, Is.EqualTo("old"));
            Assert.That(actual, Is.SameAs(forMapster));
            Assert.That(actualNonGeneric, Is.SameAs(forMapster));
            Assert.That(forMapster.Name, Is.EqualTo("old"));
        }

        private static TestCaseData Call(string name, Func<IMapper, object> autoMapper, Func<MapsterMapper.IMapper, object> mapster)
        {
            return new TestCaseData(autoMapper, mapster).SetName($"MapsTheRootOfACallLikeAutoMapper({name})");
        }

        private static List<KudosTypeDto> Kudos()
        {
            return new List<KudosTypeDto> { new() { Name = "a" }, new() { Name = "b" } };
        }

        // The type of what came back and, for a collection, its size; or null.
        private static string Shape(object result)
        {
            return result switch
            {
                null => "null",
                string text => $"string \"{text}\"",
                IEnumerable items => $"{result.GetType()} of {items.Cast<object>().Count()}",
                _ => result.GetType().ToString()
            };
        }
    }
}
