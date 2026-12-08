using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Shrooms.Presentation.Api.Middlewares;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class StorageImageCacheCleanupTests
    {
        private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Cutoff = Now - TimeSpan.FromDays(30);

        private string _cacheFolder;

        [SetUp]
        public void SetUp()
        {
            _cacheFolder = Path.Combine(Path.GetTempPath(), "simoona-cache-cleanup-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cacheFolder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_cacheFolder))
            {
                Directory.Delete(_cacheFolder, recursive: true);
            }
        }

        [Test]
        public void DeleteEntriesOlderThan_RemovesExpiredEntriesWithTheirMetadata()
        {
            var (oldImage, oldMeta) = WriteEntry("a/b/0123456789ab", Now - TimeSpan.FromDays(31));

            var deleted = StorageImageCacheCleanup.DeleteEntriesOlderThan(_cacheFolder, Cutoff);

            Assert.That(deleted, Is.EqualTo(2));
            Assert.That(File.Exists(oldImage), Is.False);
            Assert.That(File.Exists(oldMeta), Is.False);
        }

        [Test]
        public void DeleteEntriesOlderThan_KeepsRecentEntries()
        {
            var (recentImage, recentMeta) = WriteEntry("c/d/ba9876543210", Now - TimeSpan.FromDays(29));

            var deleted = StorageImageCacheCleanup.DeleteEntriesOlderThan(_cacheFolder, Cutoff);

            Assert.That(deleted, Is.Zero);
            Assert.That(File.Exists(recentImage), Is.True);
            Assert.That(File.Exists(recentMeta), Is.True);
        }

        [Test]
        public void DeleteEntriesOlderThan_RemovesAnImageLeftWithoutMetadata()
        {
            var orphan = Path.Combine(_cacheFolder, "e", "f", "ffffffffffff.jpeg");
            Directory.CreateDirectory(Path.GetDirectoryName(orphan)!);
            File.WriteAllBytes(orphan, new byte[] { 1 });
            File.SetLastWriteTimeUtc(orphan, Now - TimeSpan.FromDays(40));

            var deleted = StorageImageCacheCleanup.DeleteEntriesOlderThan(_cacheFolder, Cutoff);

            Assert.That(deleted, Is.EqualTo(1));
            Assert.That(File.Exists(orphan), Is.False);
        }

        [Test]
        public void DeleteEntriesOlderThan_SortsOldFromRecentInOneFolderAndKeepsTheFolders()
        {
            var (oldImage, oldMeta) = WriteEntry("a/b/0123456789ab", Now - TimeSpan.FromDays(31));
            var (recentImage, recentMeta) = WriteEntry("a/b/0123456789cd", Now - TimeSpan.FromDays(1));

            var deleted = StorageImageCacheCleanup.DeleteEntriesOlderThan(_cacheFolder, Cutoff);

            Assert.That(deleted, Is.EqualTo(2));
            Assert.That(new[] { oldImage, oldMeta }.Select(File.Exists), Is.All.False);
            Assert.That(new[] { recentImage, recentMeta }.Select(File.Exists), Is.All.True);

            // Left for ImageSharp to reuse: it creates an entry's folder before writing its files.
            StorageImageCacheCleanup.DeleteEntriesOlderThan(_cacheFolder, Now + TimeSpan.FromDays(1));
            Assert.That(Directory.Exists(Path.Combine(_cacheFolder, "a", "b")), Is.True);
        }

        [Test]
        public void DeleteEntriesOlderThan_DoesNothingWithoutACacheFolder()
        {
            var missing = Path.Combine(_cacheFolder, "missing");

            Assert.That(StorageImageCacheCleanup.DeleteEntriesOlderThan(missing, Cutoff), Is.Zero);
        }

        private (string Image, string Metadata) WriteEntry(string relativePath, DateTime writtenUtc)
        {
            var basePath = Path.Combine(_cacheFolder, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(basePath)!);

            var image = basePath + ".jpeg";
            var metadata = basePath + StorageImageCacheCleanup.MetadataExtension;
            File.WriteAllBytes(image, new byte[] { 1, 2, 3 });
            File.WriteAllText(metadata, "metadata");
            File.SetLastWriteTimeUtc(image, writtenUtc);
            File.SetLastWriteTimeUtc(metadata, writtenUtc);

            return (image, metadata);
        }
    }
}
