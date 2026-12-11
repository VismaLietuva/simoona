using System;
using System.IO;
using System.Threading;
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

        private static readonly DateTime Uploaded = new(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);

        private IStorage _storage;
        private StorageImageResolver _resolver;

        [SetUp]
        public void SetUp()
        {
            _storage = Substitute.For<IStorage>();
            _resolver = new StorageImageResolver(_storage, BlobKey, Tenant, Uploaded);
        }

        [Test]
        public async Task GetMetaDataAsync_UsesTheSourceTimestampWithoutAskingStorage()
        {
            var metadata = await _resolver.GetMetaDataAsync();

            Assert.That(metadata.LastWriteTimeUtc, Is.EqualTo(Uploaded));
            Assert.That(metadata.CacheControlMaxAge, Is.EqualTo(TimeSpan.FromDays(1)));
            Assert.That(_storage.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task OpenReadAsync_ReturnsASeekableCopyOfTheSource()
        {
            _storage.GetPictureAsync(BlobKey, Tenant, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Stream>(new MemoryStream(new byte[] { 1, 2, 3 })));

            await using var stream = await _resolver.OpenReadAsync();

            Assert.That(stream.CanSeek, Is.True);
            Assert.That(stream.Position, Is.Zero);
            Assert.That(((MemoryStream)stream).ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public async Task OpenReadAsync_RefusesAnImageDeletedSinceTheCheck()
        {
            _storage.GetPictureAsync(BlobKey, Tenant, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Stream>(null));

            await Assert.ThrowsAsync<StorageImageNotFoundException>(() => _resolver.OpenReadAsync());
        }

        [Test]
        public async Task OpenReadAsync_StopsWhenTheCallerHasGone()
        {
            using var aborted = new CancellationTokenSource();
            var resolver = new StorageImageResolver(_storage, BlobKey, Tenant, Uploaded, aborted.Token);
            _storage.GetPictureAsync(BlobKey, Tenant, Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    call.Arg<CancellationToken>().ThrowIfCancellationRequested();
                    return Task.FromResult<Stream>(new MemoryStream(new byte[] { 1 }));
                });
            aborted.Cancel();

            Assert.That(() => resolver.OpenReadAsync(), Throws.InstanceOf<OperationCanceledException>());
            await _storage.Received(1).GetPictureAsync(BlobKey, Tenant, aborted.Token);
        }
    }
}
