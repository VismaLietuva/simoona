using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using Shrooms.Infrastructure.Storage.AzureBlob;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class AzureStorageTests
    {
        private const string Tenant = "visma";
        private const string BlobKey = "3f2b8c1e-7d4a-4b1f-9a0e-2c6d5e8f1a3b.png";

        private BlobClient _blobClient;
        private BlobServiceClient _serviceClient;
        private AzureStorage _storage;

        [SetUp]
        public void SetUp()
        {
            _blobClient = Substitute.For<BlobClient>();

            var containerClient = Substitute.For<BlobContainerClient>();
            containerClient.GetBlobClient(BlobKey).Returns(_blobClient);

            _serviceClient = Substitute.For<BlobServiceClient>();
            _serviceClient.GetBlobContainerClient(Tenant).Returns(containerClient);

            _storage = new AzureStorage(_serviceClient);
        }

        [Test]
        public async Task GetPictureAsync_DownloadsInOneRequest()
        {
            var content = new MemoryStream(new byte[] { 1, 2, 3 });
            var download = BlobsModelFactory.BlobDownloadStreamingResult(content: content);
            _blobClient.DownloadStreamingAsync(Arg.Any<BlobDownloadOptions>(), Arg.Any<CancellationToken>())
                .Returns(Response.FromValue(download, Substitute.For<Response>()));

            var result = await _storage.GetPictureAsync(BlobKey, Tenant);

            Assert.That(result, Is.SameAs(content));
            await _blobClient.DidNotReceiveWithAnyArgs().ExistsAsync();
            await _blobClient.DidNotReceiveWithAnyArgs().OpenReadAsync(default(BlobOpenReadOptions));
        }

        [Test]
        public async Task GetPictureAsync_ReturnsNullWhenTheBlobIsMissing()
        {
            _blobClient.DownloadStreamingAsync(Arg.Any<BlobDownloadOptions>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new RequestFailedException(404, "The specified blob does not exist.", "BlobNotFound", null));

            var result = await _storage.GetPictureAsync(BlobKey, Tenant);

            Assert.That(result, Is.Null);
        }

        [Test]
        public async Task GetPictureAsync_LetsOtherStorageErrorsThrough()
        {
            _blobClient.DownloadStreamingAsync(Arg.Any<BlobDownloadOptions>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new RequestFailedException(403, "Forbidden"));

            await Assert.ThrowsAsync<RequestFailedException>(() => _storage.GetPictureAsync(BlobKey, Tenant));
        }

        [Test]
        public async Task GetPictureLastModifiedAsync_ReadsOnlyTheBlobProperties()
        {
            var lastModified = new DateTimeOffset(2026, 11, 2, 11, 30, 0, TimeSpan.FromHours(2));
            var properties = BlobsModelFactory.BlobProperties(lastModified: lastModified);
            _blobClient.GetPropertiesAsync(Arg.Any<BlobRequestConditions>(), Arg.Any<CancellationToken>())
                .Returns(Response.FromValue(properties, Substitute.For<Response>()));

            var result = await _storage.GetPictureLastModifiedAsync(BlobKey, Tenant);

            Assert.That(result, Is.EqualTo(new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc)));
            Assert.That(result!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            await _blobClient.DidNotReceiveWithAnyArgs().DownloadStreamingAsync(default(BlobDownloadOptions));
        }

        [Test]
        public async Task GetPictureLastModifiedAsync_ReturnsNullWhenTheBlobIsMissing()
        {
            _blobClient.GetPropertiesAsync(Arg.Any<BlobRequestConditions>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new RequestFailedException(404, "The specified blob does not exist.", "BlobNotFound", null));

            Assert.That(await _storage.GetPictureLastModifiedAsync(BlobKey, Tenant), Is.Null);
        }

        [Test]
        public async Task GetPictureAsync_AndGetPictureLastModifiedAsync_PassTheTokenToTheRequest()
        {
            using var aborted = new CancellationTokenSource();
            var download = BlobsModelFactory.BlobDownloadStreamingResult(content: new MemoryStream());
            _blobClient.DownloadStreamingAsync(Arg.Any<BlobDownloadOptions>(), Arg.Any<CancellationToken>())
                .Returns(Response.FromValue(download, Substitute.For<Response>()));
            _blobClient.GetPropertiesAsync(Arg.Any<BlobRequestConditions>(), Arg.Any<CancellationToken>())
                .Returns(Response.FromValue(BlobsModelFactory.BlobProperties(), Substitute.For<Response>()));

            await _storage.GetPictureAsync(BlobKey, Tenant, aborted.Token);
            await _storage.GetPictureLastModifiedAsync(BlobKey, Tenant, aborted.Token);

            await _blobClient.Received(1).DownloadStreamingAsync(Arg.Any<BlobDownloadOptions>(), aborted.Token);
            await _blobClient.Received(1).GetPropertiesAsync(Arg.Any<BlobRequestConditions>(), aborted.Token);
        }

        [Test]
        public async Task GetPictureAsync_RefusesAnUnsafeKeyBeforeAnyRequest()
        {
            await Assert.CatchAsync<ArgumentException>(() => _storage.GetPictureAsync("../appsettings.json", Tenant));
            Assert.That(_serviceClient.ReceivedCalls(), Is.Empty);
        }
    }
}
