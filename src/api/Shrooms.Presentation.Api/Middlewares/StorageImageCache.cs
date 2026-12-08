using System.IO;
using System.Threading.Tasks;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Resolvers;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Wraps the disk cache so that an entry removed while a request is looking at it counts as a
    /// cache miss. <see cref="PhysicalFileSystemCache"/> checks that the metadata file exists and
    /// ImageSharp.Web reads it a moment later, outside its retry logic: if
    /// <see cref="StorageImageCacheCleanup"/> (or another instance sharing the disk) deletes the file
    /// in between, the request would fail. Reading the metadata here, where a missing file can be
    /// answered with "not cached", makes ImageSharp.Web resize the image again instead.
    /// A cached image file that goes missing later is already retried by ImageSharp.Web.
    /// </summary>
    public class StorageImageCache : IImageCache
    {
        private readonly IImageCache _inner;

        public StorageImageCache(IImageCache inner)
        {
            _inner = inner;
        }

        public async Task<IImageCacheResolver> GetAsync(string key)
        {
            var resolver = await _inner.GetAsync(key);
            if (resolver == null)
            {
                return null;
            }

            try
            {
                var metadata = await resolver.GetMetaDataAsync();
                return new LoadedCacheResolver(resolver, metadata);
            }
            catch (IOException)
            {
                // FileNotFoundException, DirectoryNotFoundException, or a file being deleted right now.
                return null;
            }
        }

        public Task SetAsync(string key, Stream stream, ImageCacheMetadata metadata)
            => _inner.SetAsync(key, stream, metadata);

        private sealed class LoadedCacheResolver : IImageCacheResolver
        {
            private readonly IImageCacheResolver _inner;
            private readonly ImageCacheMetadata _metadata;

            public LoadedCacheResolver(IImageCacheResolver inner, ImageCacheMetadata metadata)
            {
                _inner = inner;
                _metadata = metadata;
            }

            public Task<ImageCacheMetadata> GetMetaDataAsync() => Task.FromResult(_metadata);

            public Task<Stream> OpenReadAsync() => _inner.OpenReadAsync();
        }
    }
}
