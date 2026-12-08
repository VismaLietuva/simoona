using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Shrooms.Infrastructure.Storage.AzureBlob
{
    public class AzureStorage : IStorage
    {
        private const int NotFound = 404;

        // Singleton: a client per call would build a new HTTP pipeline (and connection) every time.
        private readonly BlobServiceClient _blobServiceClient;

        public AzureStorage(BlobServiceClient blobServiceClient)
        {
            _blobServiceClient = blobServiceClient;
        }

        public async Task RemovePictureAsync(string blobKey, string tenantPicturesContainer)
        {
            await GetBlobClient(blobKey, tenantPicturesContainer).DeleteIfExistsAsync();
        }

        public async Task UploadPictureAsync(Stream stream, string blobKey, string mimeType, string tenantPicturesContainer)
        {
            var blobClient = GetBlobClient(blobKey, tenantPicturesContainer);

            var uploadOptions = new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentType = mimeType
                }
            };

            await blobClient.UploadAsync(stream, uploadOptions);
        }

        public async Task<Stream> GetPictureAsync(string blobKey, string tenantPicturesContainer, CancellationToken cancellationToken = default)
        {
            var blobClient = GetBlobClient(blobKey, tenantPicturesContainer);

            // One request: no ExistsAsync first, and no properties call as OpenReadAsync makes.
            try
            {
                var download = await blobClient.DownloadStreamingAsync(cancellationToken: cancellationToken);
                return download.Value.Content;
            }
            catch (RequestFailedException ex) when (ex.Status == NotFound)
            {
                // Missing blob or missing container.
                return null;
            }
        }

        public async Task<DateTime?> GetPictureLastModifiedAsync(string blobKey, string tenantPicturesContainer, CancellationToken cancellationToken = default)
        {
            var blobClient = GetBlobClient(blobKey, tenantPicturesContainer);

            try
            {
                var properties = await blobClient.GetPropertiesAsync(cancellationToken: cancellationToken);
                return properties.Value.LastModified.UtcDateTime;
            }
            catch (RequestFailedException ex) when (ex.Status == NotFound)
            {
                return null;
            }
        }

        private BlobClient GetBlobClient(string blobKey, string containerName)
        {
            // Blob names may contain "/"; Simoona keys never do.
            BlobKeyGuard.EnsureSafeContainer(containerName);
            BlobKeyGuard.EnsureSafeBlobKey(blobKey);

            return _blobServiceClient
                .GetBlobContainerClient(containerName)
                .GetBlobClient(blobKey);
        }
    }
}
