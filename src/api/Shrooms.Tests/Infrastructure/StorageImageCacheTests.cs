using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using Shrooms.Presentation.Api.Middlewares;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Commands;
using SixLabors.ImageSharp.Web.Resolvers;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class StorageImageCacheTests
    {
        private static readonly ImageCacheMetadata Metadata = new(
            new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 2, 9, 31, 0, DateTimeKind.Utc),
            "image/png",
            TimeSpan.FromDays(1),
            1234);

        private IImageCache _inner;
        private StorageImageCache _cache;

        [SetUp]
        public void SetUp()
        {
            _inner = Substitute.For<IImageCache>();
            _cache = new StorageImageCache(_inner);
        }

        [TestCase(typeof(FileNotFoundException))]
        [TestCase(typeof(DirectoryNotFoundException))]
        public async Task GetAsync_TreatsMetadataThatVanishedAsAMiss(Type exceptionType)
        {
            var resolver = Substitute.For<IImageCacheResolver>();
            resolver.GetMetaDataAsync().ThrowsAsync((Exception)Activator.CreateInstance(exceptionType));
            _inner.GetAsync("key").Returns(Task.FromResult(resolver));

            Assert.That(await _cache.GetAsync("key"), Is.Null);
        }

        [Test]
        public async Task GetAsync_TreatsAnImageFileThatVanishedAsAMiss()
        {
            var resolver = Substitute.For<IImageCacheResolver>();
            resolver.GetMetaDataAsync().Returns(Task.FromResult(Metadata));
            resolver.OpenReadAsync().ThrowsAsync(new FileNotFoundException());
            _inner.GetAsync("key").Returns(Task.FromResult(resolver));

            Assert.That(await _cache.GetAsync("key"), Is.Null);
        }

        [Test]
        public async Task GetAsync_ClosesTheImageFileItOpenedToCheck()
        {
            var probe = new MemoryStream(new byte[] { 1 });
            var served = new MemoryStream(new byte[] { 2 });
            var resolver = Substitute.For<IImageCacheResolver>();
            resolver.GetMetaDataAsync().Returns(Task.FromResult(Metadata));
            resolver.OpenReadAsync().Returns(Task.FromResult<Stream>(probe), Task.FromResult<Stream>(served));
            _inner.GetAsync("key").Returns(Task.FromResult(resolver));

            var result = await _cache.GetAsync("key");

            Assert.That(probe.CanRead, Is.False);
            Assert.That(await result.OpenReadAsync(), Is.SameAs(served));
        }

        [Test]
        public async Task GetAsync_ReadsTheMetadataOnce()
        {
            var resolver = Substitute.For<IImageCacheResolver>();
            resolver.GetMetaDataAsync().Returns(Task.FromResult(Metadata));
            _inner.GetAsync("key").Returns(Task.FromResult(resolver));

            var result = await _cache.GetAsync("key");

            Assert.That(await result.GetMetaDataAsync(), Is.EqualTo(Metadata));
            Assert.That(await result.GetMetaDataAsync(), Is.EqualTo(Metadata));
            await resolver.Received(1).GetMetaDataAsync();
        }

        [Test]
        public async Task GetAsync_PassesAMissThrough()
        {
            _inner.GetAsync("key").Returns(Task.FromResult<IImageCacheResolver>(null));

            Assert.That(await _cache.GetAsync("key"), Is.Null);
        }

        [Test]
        public async Task GetAsync_LetsOtherFailuresThrough()
        {
            var resolver = Substitute.For<IImageCacheResolver>();
            resolver.GetMetaDataAsync().ThrowsAsync(new InvalidOperationException());
            _inner.GetAsync("key").Returns(Task.FromResult(resolver));

            await Assert.ThrowsAsync<InvalidOperationException>(() => _cache.GetAsync("key"));
        }

        [Test]
        public void CacheKey_ChangesWithTheSourceVersion()
        {
            var cacheKey = new StorageImageCacheKey();
            var commands = new CommandCollection { { "width", "32" } };

            var withoutVersion = cacheKey.Create(Request(), commands);
            var first = Request();
            StorageImageCacheKey.SetSourceVersion(first, 100);
            var second = Request();
            StorageImageCacheKey.SetSourceVersion(second, 200);

            Assert.That(withoutVersion, Is.EqualTo(new UriRelativeLowerInvariantCacheKey().Create(Request(), commands)));
            Assert.That(cacheKey.Create(first, commands), Is.Not.EqualTo(withoutVersion));
            Assert.That(cacheKey.Create(first, commands), Is.Not.EqualTo(cacheKey.Create(second, commands)));
        }

        private static HttpContext Request()
        {
            var context = new DefaultHttpContext();
            context.Request.Path = "/storage/visma/3f2b8c1e-7d4a-4b1f-9a0e-2c6d5e8f1a3b.png";
            return context;
        }
    }
}
