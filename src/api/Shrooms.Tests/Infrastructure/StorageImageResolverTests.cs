using System;
using System.IO;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Infrastructure.Storage;
using Shrooms.Presentation.Api.Middlewares;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class StorageImageResolverTests
    {
        private const string Tenant = "visma";
        private const string BlobKey = "3f2b8c1e-7d4a-4b1f-9a0e-2c6d5e8f1a3b.jpg";

        private IStorage _storage;
        private StorageImageResolver _resolver;

        [SetUp]
        public void SetUp()
        {
            _storage = Substitute.For<IStorage>();
            _resolver = new StorageImageResolver(_storage, BlobKey, Tenant);
        }

        [Test]
        public async Task GetMetaDataAsync_UsesTheSourceTimestampWithoutReadingTheImage()
        {
            var uploaded = new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);
            _storage.GetPictureLastModifiedAsync(BlobKey, Tenant).Returns(Task.FromResult<DateTime?>(uploaded));

            var metadata = await _resolver.GetMetaDataAsync();

            Assert.That(metadata.LastWriteTimeUtc, Is.EqualTo(uploaded));
            Assert.That(metadata.CacheControlMaxAge, Is.EqualTo(TimeSpan.FromDays(1)));
            await _storage.DidNotReceiveWithAnyArgs().GetPictureAsync(default, default);
        }

        [Test]
        public void GetMetaDataAsync_RefusesADeletedImage()
        {
            // ImageSharp.Web calls this on cache hits too, so a deleted picture is not served from the disk cache.
            _storage.GetPictureLastModifiedAsync(BlobKey, Tenant).Returns(Task.FromResult<DateTime?>(null));

            Assert.ThrowsAsync<StorageImageNotFoundException>(() => _resolver.GetMetaDataAsync());
        }

        [Test]
        public async Task OpenReadAsync_ReturnsASeekableCopyOfTheSource()
        {
            _storage.GetPictureAsync(BlobKey, Tenant).Returns(Task.FromResult<Stream>(new MemoryStream(new byte[] { 1, 2, 3 })));

            await using var stream = await _resolver.OpenReadAsync();

            Assert.That(stream.CanSeek, Is.True);
            Assert.That(stream.Position, Is.Zero);
            Assert.That(((MemoryStream)stream).ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public void OpenReadAsync_RefusesAnImageDeletedSinceTheCheck()
        {
            _storage.GetPictureAsync(BlobKey, Tenant).Returns(Task.FromResult<Stream>(null));

            Assert.ThrowsAsync<StorageImageNotFoundException>(() => _resolver.OpenReadAsync());
        }
    }
}
