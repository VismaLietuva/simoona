using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AutoMapper;
using AutoMapper.Internal;
using NUnit.Framework;
using Shrooms.Presentation.ModelMappings;
using Shrooms.Presentation.ModelMappings.MapsterSetup;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// The maps production runs onto an entity loaded from the database, Map(source, existing). The parity gate compares the
    /// values that come out; on a tracked entity it also matters which navigation objects and collections are kept, replaced
    /// or cleared, because EF reads a replaced object as a new one. Each map here must treat them as AutoMapper does, except
    /// where InPlaceDifferences says why the difference cannot reach the database.
    /// </summary>
    [TestFixture]
    public class InPlaceMappingTests
    {
        // With their call sites. AbstractWebApiController.Put serves the controllers that do not override it.
        private static readonly string[] InPlaceMaps =
        {
            "CommitteePostDto → Committee", // CommitteesService.CreateCommitteeModelAsync
            "CommitteePostViewModel → Committee", // AbstractWebApiController.Put (CommitteesController)
            "FloorPostViewModel → Floor", // AbstractWebApiController.Put (FloorController)
            "OrganizationPostViewModel → Organization", // AbstractWebApiController.Put (OrganizationController)
            "QualificationLevelPostViewModel → QualificationLevel", // AbstractWebApiController.Put (QualificationLevelController)
            "OfficePostViewModel → Office", // OfficeController.Put
            "RoomPostViewModel → Room", // RoomController.Put
            "RoomTypePostViewModel → RoomType", // RoomTypeController.Put
            "RoleMiniViewModel → ApplicationRole", // RolesController.Put
            "ApplicationUserPutJobInfoViewModel → ApplicationUser", // UserDeprecatedController.PutJobInfo
            "ApplicationUserPutPersonalInfoViewModel → ApplicationUser", // UserDeprecatedController.PutPersonalInfo
            "ApplicationUserShroomsInfoViewModel → ApplicationUser" // UserDeprecatedController.PutShroomsInfo
        };

        // Members of an in-place map that Mapster treats differently from AutoMapper, with why that is harmless.
        private static readonly Dictionary<string, (string[] Members, string Reason)> InPlaceDifferences = new()
        {
            ["CommitteePostDto → Committee"] = (new[] { "Delegates", "Leads" },
                "AutoMapper refills the loaded collections and Mapster assigns new ones, but CreateCommitteeModelAsync replaces both " +
                "with users loaded from the database right after mapping, so neither reaches SaveChanges.")
        };

        private static readonly Lazy<(IMapper AutoMapper, MapsterMapper.IMapper Mapster, Dictionary<string, TypeMap> Maps)> Mappers = new(() =>
        {
            var config = new MapperConfiguration(cfg => cfg.AddMaps(MappingAssemblies.Names));
            return (config.CreateMapper(), new ShroomsMapper(MapsterConfiguration.Create()),
                config.Internal().GetAllTypeMaps().ToDictionary(m => MappingSamples.Name(m.SourceType, m.DestinationType)));
        });

        private static IEnumerable<TestCaseData> Maps()
        {
            return InPlaceMaps.Select(name => new TestCaseData(name).SetName($"TreatsLoadedNavigationsLikeAutoMapper({name})"));
        }

        [TestCaseSource(nameof(Maps))]
        public void TreatsLoadedNavigationsLikeAutoMapper(string name)
        {
            var (autoMapper, mapster, maps) = Mappers.Value;
            Assert.That(maps, Does.ContainKey(name), "AutoMapper has no such map: the call site may have changed.");
            var map = maps[name];

            var differing = new SortedSet<string>(StringComparer.Ordinal);
            var compared = 0;
            foreach (var source in Samples(map))
            {
                var expected = MapOntoExisting(source(), map, (s, d) => autoMapper.Map(s, d, map.SourceType, map.DestinationType));
                if (expected == null)
                {
                    // AutoMapper cannot map this sample onto an existing destination either; the parity gate covers the values.
                    continue;
                }

                var actual = MapOntoExisting(source(), map, (s, d) => mapster.Map(s, d, map.SourceType, map.DestinationType));
                Assert.That(actual, Is.Not.Null, $"{name}: Mapster throws on a sample AutoMapper maps onto an existing destination.");
                compared++;
                foreach (var member in expected.Keys.Where(member => expected[member] != actual[member]))
                {
                    differing.Add(member);
                    TestContext.Out.WriteLine($"{name}.{member}: AutoMapper {expected[member]}, Mapster {actual[member]}");
                }
            }

            var allowed = InPlaceDifferences.TryGetValue(name, out var difference) ? difference.Members : Array.Empty<string>();
            Assert.That(compared, Is.GreaterThan(0), $"{name}: no sample maps onto an existing destination; add a hand-written one.");
            Assert.That(differing, Is.EquivalentTo(allowed), $"{name}: the navigations Mapster treats differently from AutoMapper are not the ones InPlaceDifferences lists.");
        }

        private static IEnumerable<Func<object>> Samples(TypeMap map)
        {
            yield return () => MappingSamples.Fill(map.SourceType);
            yield return () => MappingSamples.Empty(map.SourceType);
            if (MapsterParityTests.HandWrittenSamples.TryGetValue((map.SourceType, map.DestinationType), out var handWritten))
            {
                foreach (var sample in handWritten)
                {
                    yield return sample;
                }
            }
        }

        // What happened to each navigation of a populated destination (reference-typed members other than strings), or null
        // when the mapping throws.
        private static Dictionary<string, string> MapOntoExisting(object source, TypeMap map, Func<object, object, object> mapOnto)
        {
            var destination = MappingSamples.Fill(map.DestinationType, "existing-");
            var navigations = map.DestinationType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType && p.PropertyType != typeof(string))
                .ToList();
            var before = navigations.ToDictionary(p => p.Name, p => p.GetValue(destination));
            var itemsBefore = navigations.ToDictionary(p => p.Name, p => (before[p.Name] as IEnumerable)?.Cast<object>().ToList());

            object result;
            try
            {
                result = mapOnto(source, destination);
            }
            catch (Exception)
            {
                return null;
            }

            return navigations.ToDictionary(p => p.Name, p => State(before[p.Name], itemsBefore[p.Name], p.GetValue(result)));
        }

        private static string State(object before, List<object> itemsBefore, object after)
        {
            if (before == null)
            {
                return after == null ? "left null" : "set";
            }

            if (!ReferenceEquals(before, after))
            {
                return after == null ? "cleared" : "replaced";
            }

            if (itemsBefore == null)
            {
                return "kept";
            }

            var itemsAfter = ((IEnumerable)after).Cast<object>().ToList();
            return itemsBefore.SequenceEqual(itemsAfter) ? "kept with its items" : "kept, items changed";
        }
    }
}
