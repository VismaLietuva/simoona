using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Shrooms.Infrastructure.Storage
{
    public interface IStorage
    {
        Task UploadPictureAsync(Stream stream, string blobKey, string mimeType, string tenantPicturesContainer);

        Task RemovePictureAsync(string blobKey, string tenantPicturesContainer);

        Task<Stream> GetPictureAsync(string blobKey, string tenantPicturesContainer, CancellationToken cancellationToken = default);

        /// <summary>When the picture was last written (UTC), or null when it does not exist. Reads no content.</summary>
        Task<DateTime?> GetPictureLastModifiedAsync(string blobKey, string tenantPicturesContainer, CancellationToken cancellationToken = default);
    }
}