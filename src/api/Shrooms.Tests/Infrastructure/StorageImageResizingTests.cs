using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Infrastructure.Storage;
using Shrooms.Presentation.Api.Middlewares;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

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
            await _storage.Received(1).GetPictureAsync(blobKey, Tenant);
        }

        [Test]
        public async Task Resize_ChecksTheOriginalOnEveryRequestWithoutReadingItsContent()
        {
            var blobKey = StoreImage();

            await SendAsync(blobKey, "?width=32");
            await SendAsync(blobKey, "?width=32");

            await _storage.Received(2).GetPictureLastModifiedAsync(blobKey, Tenant);
            await _storage.Received(1).GetPictureAsync(blobKey, Tenant);
        }

        [Test]
        public async Task Resize_StopsServingACachedCopyOnceTheOriginalIsDeleted()
        {
            // Anonymization and a new profile photo delete the original but not the resized copies on disk.
            var blobKey = StoreImage();
            var cached = await SendAsync(blobKey, "?width=32");
            Assert.That(cached.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            _storage.GetPictureLastModifiedAsync(blobKey, Tenant).Returns(Task.FromResult<DateTime?>(null));
            var afterDelete = await SendAsync(blobKey, "?width=32");

            Assert.That(afterDelete.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(ReadBody(afterDelete), Is.Empty);
            Assert.That(afterDelete.Response.Headers.CacheControl.ToString(), Is.Empty);
        }

        [Test]
        public async Task Resize_ReadsStorageOncePerVariant()
        {
            var blobKey = StoreImage();

            await SendAsync(blobKey, "?width=32");
            await SendAsync(blobKey, "?width=64");

            await _storage.Received(2).GetPictureAsync(blobKey, Tenant);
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
            _storage.GetPictureLastModifiedAsync(blobKey, Tenant).Returns(Task.FromResult<DateTime?>(null));

            var context = await SendAsync(blobKey, "?width=32");

            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(context.Response.Headers.CacheControl.ToString(), Is.Empty);
            await _storage.DidNotReceiveWithAnyArgs().GetPictureAsync(default, default);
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

        private string StoreImage()
        {
            var blobKey = $"{Guid.NewGuid()}.png";
            var png = CreatePng();

            // Download streams cannot seek; make sure the resolver does not rely on it.
            _storage.GetPictureLastModifiedAsync(blobKey, Tenant).Returns(Task.FromResult<DateTime?>(Uploaded));
            _storage.GetPictureAsync(blobKey, Tenant)
                .Returns(_ => Task.FromResult<Stream>(new ForwardOnlyStream(png)));

            return blobKey;
        }

        private async Task<HttpContext> SendAsync(string blobKey, string query, string tenant = Tenant)
        {
            using var scope = _services.CreateScope();

            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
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

        private static byte[] CreatePng()
        {
            using var image = new Image<Rgba32>(100, 100, Color.CornflowerBlue);
            using var stream = new MemoryStream();
            image.SaveAsPng(stream);
            return stream.ToArray();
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
