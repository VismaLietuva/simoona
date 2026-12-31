using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// The maps production runs onto an entity loaded from the database, Map(source, existing). On a tracked entity it matters
    /// which navigation objects and collections are kept, replaced or cleared, because EF reads a replaced object as a new
    /// one. Their snapshots record that for each sample mapped onto an existing destination; these tests make sure every such
    /// map has those cases, so MappingSnapshotTests checks them.
    /// </summary>
    [TestFixture]
    public class InPlaceMappingTests
    {
        // With their call sites. AbstractWebApiController.Put serves the controllers that do not override it.
        // CommitteePostDto -> Committee assigns new Leads and Delegates lists where AutoMapper refilled the loaded ones;
        // CreateCommitteeModelAsync replaces both with users loaded from the database right after mapping.
        private static readonly string[] InPlaceMaps =
        {
            "CommitteePostDto__Committee", // CommitteesService.CreateCommitteeModelAsync
            "CommitteePostViewModel__Committee", // AbstractWebApiController.Put (CommitteesController)
            "FloorPostViewModel__Floor", // AbstractWebApiController.Put (FloorController)
            "OrganizationPostViewModel__Organization", // AbstractWebApiController.Put (OrganizationController)
            "QualificationLevelPostViewModel__QualificationLevel", // AbstractWebApiController.Put (QualificationLevelController)
            "OfficePostViewModel__Office", // OfficeController.Put
            "RoomPostViewModel__Room", // RoomController.Put
            "RoomTypePostViewModel__RoomType", // RoomTypeController.Put
            "RoleMiniViewModel__ApplicationRole", // RolesController.Put
            "ApplicationUserPutJobInfoViewModel__ApplicationUser", // UserDeprecatedController.PutJobInfo
            "ApplicationUserPutPersonalInfoViewModel__ApplicationUser", // UserDeprecatedController.PutPersonalInfo
            "ApplicationUserShroomsInfoViewModel__ApplicationUser" // UserDeprecatedController.PutShroomsInfo
        };

        [TestCaseSource(nameof(InPlaceMaps))]
        public void HasItsUpdatesInItsSnapshot(string map)
        {
            var path = Path.Combine(MappingSnapshots.OutputDirectory(TestContext.CurrentContext.TestDirectory), map + ".json");
            Assert.That(File.Exists(path), Is.True, $"{map} has no snapshot: the call site may have changed.");

            var updates = ((JObject)MappingSnapshots.Read(path)["cases"]!).Properties()
                .Where(c => c.Name.Contains(" onto an existing ") && c.Value["result"] != null)
                .ToList();

            Assert.That(updates, Is.Not.Empty, $"No sample of {map} maps onto an existing destination; add a hand-written one.");
            Assert.That(updates.Select(c => c.Value["navigations"]), Has.All.Not.Null, $"{map}: an update case does not record its navigations.");
        }
    }
}
