using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Committee;
using Shrooms.Premium.DataTransferObjects.Models.Committees;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using Shrooms.Presentation.WebViewModels.Models.Users.Kudos;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// What the application's IMapper returns at the root of a call, where the snapshots do not reach: they map non-null
    /// sources through the non-generic API. The expected results are what AutoMapper returned, which the call sites were
    /// written against.
    /// </summary>
    [TestFixture]
    public class ShroomsMapperTests
    {
        private static readonly Lazy<MapsterMapper.IMapper> Mapper = new(() => new ShroomsMapper(MapsterConfiguration.Create()));

        private static IEnumerable<TestCaseData> RootCalls()
        {
            yield return Call("null to IEnumerable", m => m.Map<IEnumerable<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to IEnumerable, both types given", m => m.Map<IEnumerable<KudosTypeDto>, IEnumerable<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to ICollection", m => m.Map<ICollection<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to IList", m => m.Map<IList<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to IReadOnlyList", m => m.Map<IReadOnlyList<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to IReadOnlyCollection", m => m.Map<IReadOnlyCollection<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to List", m => m.Map<List<KudosTypeViewModel>>(null), Empty<List<KudosTypeViewModel>>());
            yield return Call("null to array", m => m.Map<KudosTypeViewModel[]>(null), Empty<KudosTypeViewModel[]>());
            yield return Call("null to HashSet", m => m.Map<HashSet<KudosTypeViewModel>>(null), Empty<HashSet<KudosTypeViewModel>>());
            yield return Call("null to ISet", m => m.Map<ISet<KudosTypeViewModel>>(null), Empty<HashSet<KudosTypeViewModel>>());
            yield return Call("null to Dictionary", m => m.Map<Dictionary<string, int>>(null), Empty<Dictionary<string, int>>());
            yield return Call("null to IDictionary", m => m.Map<IDictionary<string, int>>(null), Empty<Dictionary<string, int>>());
            yield return Call("null to string", m => m.Map<string>(null), "null");
            yield return Call("null to an object", m => m.Map<Committee>(null), "null");
            yield return Call("null to an object, both types given", m => m.Map<CommitteePostDto, Committee>(null), "null");
            yield return Call("null to a collection, non-generic", m => m.Map(null, typeof(KudosTypeDto[]), typeof(List<KudosTypeViewModel>)), "null");
            yield return Call("a list", m => m.Map<List<KudosTypeViewModel>>(Kudos()), $"{typeof(List<KudosTypeViewModel>)} of 2");
            yield return Call("a lazy sequence to IEnumerable", m => m.Map<IEnumerable<KudosTypeViewModel>>(Kudos().Select(k => k)), $"{typeof(List<KudosTypeViewModel>)} of 2");
            yield return Call("an object onto no destination", m => m.Map(new CommitteePostDto { Name = "new" }, (Committee)null), typeof(Committee).ToString());
        }

        [TestCaseSource(nameof(RootCalls))]
        public void MapsTheRootOfACallLikeAutoMapperDid(Func<MapsterMapper.IMapper, object> map, string expected)
        {
            Assert.That(Shape(map(Mapper.Value)), Is.EqualTo(expected));
        }

        [Test]
        public void ReturnsTheDestinationUntouched_ForANullSourceMappedOntoIt()
        {
            var existing = new Committee { Name = "old" };

            var mapped = Mapper.Value.Map((CommitteePostDto)null, existing);
            var mappedNonGeneric = Mapper.Value.Map(null, existing, typeof(CommitteePostDto), typeof(Committee));

            Assert.That(mapped, Is.SameAs(existing));
            Assert.That(mappedNonGeneric, Is.SameAs(existing));
            Assert.That(existing.Name, Is.EqualTo("old"));
        }

        private static TestCaseData Call(string name, Func<MapsterMapper.IMapper, object> map, string expected)
        {
            return new TestCaseData(map, expected).SetName($"MapsTheRootOfACallLikeAutoMapperDid({name})");
        }

        private static string Empty<T>()
        {
            return $"{typeof(T)} of 0";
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
