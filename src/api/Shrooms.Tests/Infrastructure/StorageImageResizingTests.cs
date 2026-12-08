using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Infrastructure.Storage;
using Shrooms.Presentation.Api.Filters;
using Shrooms.Presentation.Api.Middlewares;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Resolvers;

namespace Shrooms.Tests.Infrastructure
{
    /// <summary>
    /// Runs the production ImageSharp.Web setup (<see cref="StorageImageResizing"/>) against a fake
    /// <see cref="IStorage"/> and a temporary disk cache.
    /// </summary>
    [TestFixture]
    public class StorageImageResizingTests
    {
        private const string Tenant = "visma";
        private const int FallThroughStatus = StatusCodes.Status418ImATeapot;
        private const string ExpectedCacheControl = "private, max-age=86400";

        private static readonly DateTime Uploaded = new(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);

        private string _cacheRoot;
        private IStorage _storage;
        private ServiceProvider _services;
        private RequestDelegate _pipeline;

        [SetUp]
        public void SetUp()
        {
            _cacheRoot = Path.Combine(Path.GetTempPath(), "simoona-image-cache-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cacheRoot);

            _storage = Substitute.For<IStorage>();
            BuildPipeline();
        }

        [TearDown]
        public void TearDown()
        {
            _services.Dispose();

            if (Directory.Exists(_cacheRoot))
            {
                Directory.Delete(_cacheRoot, recursive: true);
            }
        }

        [Test]
        public async Task Resize_ServesARepeatRequestFromTheCacheWithoutDownloading()
        {
            var blobKey = StoreImage();

            var first = await SendAsync(blobKey, "?width=32");
            var second = await SendAsync(blobKey, "?width=32");

            Assert.That(first.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(second.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ReadBody(second), Is.EqualTo(ReadBody(first)));
            Assert.That(ReadBody(second), Is.Not.Empty);
            await _storage.Received(1).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Resize_ChecksTheOriginalOnEveryRequestWithoutReadingItsContent()
        {
            var blobKey = StoreImage();

            await SendAsync(blobKey, "?width=32");
            await SendAsync(blobKey, "?width=32");

            await _storage.Received(2).GetPictureLastModifiedAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
            await _storage.Received(1).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Resize_StopsServingACachedCopyOnceTheOriginalIsDeleted()
        {
            // Anonymization and a new profile photo delete the original but not the resized copies on disk.
            var blobKey = StoreImage();
            var cached = await SendAsync(blobKey, "?width=32");
            Assert.That(cached.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            _storage.GetPictureLastModifiedAsync(blobKey, Tenant, Arg.Any<CancellationToken>()).Returns(Task.FromResult<DateTime?>(null));
            var afterDelete = await SendAsync(blobKey, "?width=32");

            Assert.That(afterDelete.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(ReadBody(afterDelete), Is.Empty);
            Assert.That(afterDelete.Response.Headers.CacheControl.ToString(), Is.Empty);
        }

        [Test]
        public async Task Resize_RedoesTheCopyWhenTheSourceIsReplacedUnderTheSameName()
        {
            var blobKey = StoreImage();
            var original = await SendAsync(blobKey, "?width=32");

            // Same name, new content and timestamp; within ImageSharp's 30 s source-metadata memory.
            StoreImage(blobKey, Color.OrangeRed, Uploaded.AddMinutes(5));
            var replaced = await SendAsync(blobKey, "?width=32");

            Assert.That(replaced.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ReadBody(replaced), Is.Not.EqualTo(ReadBody(original)));
            await _storage.Received(2).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Resize_TreatsCacheMetadataDeletedMidRequestAsAMiss()
        {
            // The cleanup (or another instance) deletes an expired entry's metadata after the cache found
            // it but before ImageSharp reads it.
            var deleting = new DeleteMetadataAfterLookupCache(_cacheRoot);
            BuildPipeline(inner => deleting.Wrap(inner));
            var blobKey = StoreImage();
            await SendAsync(blobKey, "?width=32");

            deleting.Armed = true;
            var context = await SendAsync(blobKey, "?width=32");

            Assert.That(deleting.Deleted, Is.True);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ReadBody(context), Is.Not.Empty);
            await _storage.Received(2).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [TestCase(1)]
        [TestCase(3)]
        public async Task Resize_TreatsACachedImageWhoseFileWentMissingAsAMiss(int requests)
        {
            // A request rewrote an expired entry while the cleanup was deleting it: the new metadata
            // stayed, the new image went. ImageSharp's own retry would find the same metadata again.
            var blobKey = StoreImage();
            await SendAsync(blobKey, "?width=32");
            var images = Directory.GetFiles(_cacheRoot, "*", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(StorageImageCacheCleanup.MetadataExtension, StringComparison.Ordinal))
                .ToList();
            Assert.That(images, Is.Not.Empty);
            images.ForEach(File.Delete);

            for (var i = 0; i < requests; i++)
            {
                var context = await SendAsync(blobKey, "?width=32");

                Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
                Assert.That(ReadBody(context), Is.Not.Empty);
            }

            // Resized once more, then served from the rewritten entry.
            await _storage.Received(2).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Resize_NestsCacheEntriesTwoFoldersDeep()
        {
            var cacheFolder = Path.Combine(_cacheRoot, StorageImageResizing.CacheFolder);

            await SendAsync(StoreImage(), "?width=32");
            await SendAsync(StoreImage(), "?width=64");

            var files = Directory.GetFiles(cacheFolder, "*", SearchOption.AllDirectories);
            Assert.That(files, Has.Length.EqualTo(4));
            Assert.That(
                files.Select(file => Path.GetRelativePath(cacheFolder, file).Split(Path.DirectorySeparatorChar).Length),
                Is.All.EqualTo(3));
        }

        [Test]
        public async Task Resize_PassesTheRequestTokenToEveryStorageRead()
        {
            var blobKey = StoreImage();
            using var aborted = new CancellationTokenSource();

            await SendAsync(blobKey, "?width=32", requestAborted: aborted.Token);

            await _storage.Received(1).GetPictureLastModifiedAsync(blobKey, Tenant, aborted.Token);
            await _storage.Received(1).GetPictureAsync(blobKey, Tenant, aborted.Token);
        }

        [Test]
        public async Task Resize_AnswersAnAbortedRequestWith499WithoutDownloading()
        {
            var blobKey = StoreImage();

            var context = await SendAsync(blobKey, "?width=32", requestAborted: new CancellationToken(true));

            Assert.That(context.Response.StatusCode, Is.EqualTo(RequestAbortedExceptionFilter.ClientClosedRequest));
            await _storage.DidNotReceiveWithAnyArgs().GetPictureAsync(default, default, default);
        }

        [Test]
        public async Task Resize_ReadsStorageOncePerVariant()
        {
            var blobKey = StoreImage();

            await SendAsync(blobKey, "?width=32");
            await SendAsync(blobKey, "?width=64");

            await _storage.Received(2).GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Resize_KeepsTheImageOutOfSharedCachesForADay()
        {
            var blobKey = StoreImage();

            var fresh = await SendAsync(blobKey, "?width=32");
            var cached = await SendAsync(blobKey, "?width=32");

            Assert.That(fresh.Response.Headers.CacheControl.ToString(), Is.EqualTo(ExpectedCacheControl));
            Assert.That(cached.Response.Headers.CacheControl.ToString(), Is.EqualTo(ExpectedCacheControl));
        }

        [Test]
        public async Task Resize_AnswersAMissingImageWith404()
        {
            var blobKey = $"{Guid.NewGuid()}.png";
            _storage.GetPictureLastModifiedAsync(blobKey, Tenant, Arg.Any<CancellationToken>()).Returns(Task.FromResult<DateTime?>(null));

            var context = await SendAsync(blobKey, "?width=32");

            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(context.Response.Headers.CacheControl.ToString(), Is.Empty);
            await _storage.DidNotReceiveWithAnyArgs().GetPictureAsync(default, default, default);
        }

        [Test]
        public async Task Resize_LeavesAnUnknownTenantToTheNextMiddleware()
        {
            var blobKey = $"{Guid.NewGuid()}.png";

            var context = await SendAsync(blobKey, "?width=32", tenant: "unknown");

            Assert.That(context.Response.StatusCode, Is.EqualTo(FallThroughStatus));
            Assert.That(_storage.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task PlainRequest_IsLeftToTheStorageEndpoint()
        {
            var blobKey = StoreImage();

            var context = await SendAsync(blobKey, string.Empty);

            Assert.That(context.Response.StatusCode, Is.EqualTo(FallThroughStatus));
            Assert.That(_storage.ReceivedCalls(), Is.Empty);
        }

        private void BuildPipeline(Func<IImageCache, IImageCache> wrapDiskCache = null)
        {
            _services?.Dispose();

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    [$"Organizations:{Tenant}"] = "Visma",
                    [$"ConnectionStrings:{Tenant}"] = "Server=unused"
                })
                .Build();

            var environment = Substitute.For<IWebHostEnvironment>();
            environment.ContentRootPath.Returns(_cacheRoot);
            environment.WebRootPath.Returns(_cacheRoot);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddSingleton(environment);
            services.AddSingleton(_storage);
            services.AddStorageImageResizing(_cacheRoot);

            if (wrapDiskCache != null)
            {
                services.Replace(ServiceDescriptor.Singleton<IImageCache>(sp => new StorageImageCache(
                    wrapDiskCache(ActivatorUtilities.CreateInstance<PhysicalFileSystemCache>(sp)))));
            }

            _services = services.BuildServiceProvider();

            var app = new ApplicationBuilder(_services);
            app.UseStorageImageResizing();

            // Stands in for the plain "/storage" endpoint and everything after ImageSharp.
            app.Run(context =>
            {
                context.Response.StatusCode = FallThroughStatus;
                return Task.CompletedTask;
            });

            _pipeline = app.Build();
        }

        private string StoreImage(string blobKey = null, Color? color = null, DateTime? lastModified = null)
        {
            blobKey ??= $"{Guid.NewGuid()}.png";
            var png = CreatePng(color ?? Color.CornflowerBlue);

            // Storage honours the token as the Azure SDK does. Download streams cannot seek; make sure
            // the resolver does not rely on it.
            _storage.GetPictureLastModifiedAsync(blobKey, Tenant, Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    call.Arg<CancellationToken>().ThrowIfCancellationRequested();
                    return Task.FromResult<DateTime?>(lastModified ?? Uploaded);
                });
            _storage.GetPictureAsync(blobKey, Tenant, Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    call.Arg<CancellationToken>().ThrowIfCancellationRequested();
                    return Task.FromResult<Stream>(new ForwardOnlyStream(png));
                });

            return blobKey;
        }

        private async Task<HttpContext> SendAsync(string blobKey, string query, string tenant = Tenant, CancellationToken requestAborted = default)
        {
            using var scope = _services.CreateScope();

            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = requestAborted };
            context.Request.Method = HttpMethods.Get;
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("localhost");
            context.Request.Path = $"/storage/{tenant}/{blobKey}";
            context.Request.QueryString = new QueryString(query);
            context.Response.Body = new MemoryStream();

            await _pipeline(context);

            return context;
        }

        private static byte[] ReadBody(HttpContext context)
        {
            return ((MemoryStream)context.Response.Body).ToArray();
        }

        private static byte[] CreatePng(Color color)
        {
            using var image = new Image<Rgba32>(100, 100, color);
            using var stream = new MemoryStream();
            image.SaveAsPng(stream);
            return stream.ToArray();
        }

        /// <summary>Deletes every cached metadata file right after the disk cache has found an entry.</summary>
        private sealed class DeleteMetadataAfterLookupCache : IImageCache
        {
            private readonly string _cacheRoot;
            private IImageCache _inner;

            public DeleteMetadataAfterLookupCache(string cacheRoot) => _cacheRoot = cacheRoot;

            public bool Armed { get; set; }

            public bool Deleted { get; private set; }

            public IImageCache Wrap(IImageCache inner)
            {
                _inner = inner;
                return this;
            }

            public async Task<IImageCacheResolver> GetAsync(string key)
            {
                var resolver = await _inner.GetAsync(key);
                if (resolver != null && Armed)
                {
                    foreach (var metadata in Directory.GetFiles(_cacheRoot, "*" + StorageImageCacheCleanup.MetadataExtension, SearchOption.AllDirectories))
                    {
                        File.Delete(metadata);
                        Deleted = true;
                    }
                }

                return resolver;
            }

            public Task SetAsync(string key, Stream stream, ImageCacheMetadata metadata) => _inner.SetAsync(key, stream, metadata);
        }

        private sealed class ForwardOnlyStream : MemoryStream
        {
            public ForwardOnlyStream(byte[] bytes)
                : base(bytes, writable: false)
            {
            }

            public override bool CanSeek => false;

            public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

            public override long Position
            {
                get => base.Position;
                set => throw new NotSupportedException();
            }

            public override long Length => throw new NotSupportedException();
        }
    }
}
