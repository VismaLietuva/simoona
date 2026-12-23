using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapster;
using NUnit.Framework;
using Shrooms.Presentation.ModelMappings.MapsterSetup;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// Every map gives what its snapshot in Snapshots/ says. A change to a register that changes a result fails here: if the
    /// change is meant, run Regenerate and review the snapshot diff with the code change.
    /// </summary>
    /// <remarks>
    /// The snapshots were taken from Mapster when AutoMapper was removed. Their results equal AutoMapper's, except:
    /// <list type="bullet">
    /// <item>The "generated" cases of nine maps. AutoMapper threw on them ("Missing type map configuration"), because a member
    /// has no registered map; Mapster maps that member by name. FloorPostViewModel.Rooms and
    /// QualificationLevelPostViewModel.ApplicationUsers become new entities this way. The others are ApplicationUserViewModel →
    /// ApplicationUser, Certificate → CertificatePostViewModel, CommentViewModel → Comment, PostDto → EventPostViewModel,
    /// RoomViewModel → Room, Room → RoomPostViewModel and UserKudosInformationDto → UserKudosInformationViewModel.</item>
    /// <item>AbstractClassifierViewModel and AbstractClassifierPostViewModel onto an existing Language, which nothing in the
    /// application does. AutoMapper used the Language map for it; Mapster uses the AbstractClassifier one, which keeps
    /// OrganizationId ("empty") and refuses to create the abstract Parent and Children ("generated").</item>
    /// </list>
    /// Navigations are what Mapster does. It often assigns a new collection where AutoMapper refilled the existing one.
    /// </remarks>
    [TestFixture]
    public class MappingSnapshotTests
    {
        private static readonly Lazy<(TypeAdapterConfig Config, MapsterMapper.IMapper Mapper)> Mapster = new(() =>
        {
            var config = MapsterConfiguration.Create();
            return (config, new ShroomsMapper(config));
        });

        private static string SnapshotDirectory => MappingSnapshots.OutputDirectory(Path.GetDirectoryName(typeof(MappingSnapshotTests).Assembly.Location)!);

        private static IEnumerable<TestCaseData> Snapshots()
        {
            return Directory.EnumerateFiles(SnapshotDirectory, "*.json")
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new TestCaseData(Path.GetFileName(path)).SetName($"MapsLikeItsSnapshot({Path.GetFileNameWithoutExtension(path)})"));
        }

        [TestCaseSource(nameof(Snapshots))]
        public void MapsLikeItsSnapshot(string fileName)
        {
            var expected = MappingSnapshots.Read(Path.Combine(SnapshotDirectory, fileName));
            var (source, destination) = MappingSnapshots.Pair(expected);

            var actual = MappingSnapshots.Take(Mapster.Value.Mapper, Mapster.Value.Config, source, destination);

            var differences = MappingSnapshots.Differences(expected, actual);
            Assert.That(differences, Is.Empty,
                $"{MappingSamples.Name(source, destination)} no longer maps as its snapshot says, at {MappingSamples.Paths(differences)}. " +
                $"If that is meant, run {nameof(Regenerate)} and commit the snapshot diff with the change.");
        }

        [Test]
        public void EveryRegisteredPair_HasASnapshot()
        {
            var covered = Directory.EnumerateFiles(SnapshotDirectory, "*.json").Select(path => MappingSnapshots.Pair(MappingSnapshots.Read(path))).ToHashSet();

            var missing = MappingSnapshots.RegisteredPairs(Mapster.Value.Config)
                .Where(pair => !covered.Contains(pair))
                .Select(pair => MappingSamples.Name(pair.Source, pair.Destination))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            Assert.That(missing, Is.Empty, $"Registered in Mapster without a snapshot; run {nameof(Regenerate)}: {string.Join(", ", missing)}");
        }

        [Test]
        public void Configuration_Compiles()
        {
            Assert.DoesNotThrow(() => MapsterConfiguration.Create().Compile());
        }

        /// <summary>
        /// Rewrites the snapshot of every pair that has one or is registered in Mapster, from what the config does now, into
        /// the source tree. Review the diff before committing it: each changed line is a changed result.
        /// </summary>
        [Test]
        [Explicit("Writes the snapshot files: run it when a mapping change is meant.")]
        public void Regenerate()
        {
            var directory = MappingSnapshots.SourceDirectory();
            Directory.CreateDirectory(directory);
            var existing = Directory.EnumerateFiles(directory, "*.json").ToList();
            var pairs = existing.Select(path => MappingSnapshots.Pair(MappingSnapshots.Read(path)))
                .Concat(MappingSnapshots.RegisteredPairs(Mapster.Value.Config))
                .Distinct()
                .ToList();

            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (source, destination) in pairs)
            {
                var path = Path.Combine(directory, MappingSnapshots.FileName(source, destination));
                if (!written.Add(path))
                {
                    throw new InvalidOperationException($"Two pairs share the snapshot file {Path.GetFileName(path)}; make MappingSamples.Name tell them apart.");
                }

                MappingSnapshots.Write(path, MappingSnapshots.Take(Mapster.Value.Mapper, Mapster.Value.Config, source, destination));
            }

            foreach (var stale in existing.Where(path => !written.Contains(path)))
            {
                File.Delete(stale);
            }

            TestContext.Out.WriteLine($"Wrote {written.Count} snapshots to {directory}.");
        }
    }
}
