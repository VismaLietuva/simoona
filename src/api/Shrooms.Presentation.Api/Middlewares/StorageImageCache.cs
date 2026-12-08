using System.IO;
using System.Threading.Tasks;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Resolvers;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Wraps the disk cache so that an entry losing either of its files counts as a cache miss, and
    /// ImageSharp.Web resizes the image again instead of failing the request.
    /// <see cref="PhysicalFileSystemCache"/> only checks that the metadata file exists. Two
    /// interleavings with <see cref="StorageImageCacheCleanup"/> (or another instance sharing the
    /// disk) break that:
    /// <list type="bullet">
    /// <item>The metadata file is deleted between that check and ImageSharp.Web reading it, outside
    /// its retry logic.</item>
    /// <item>A request rewrites an expired entry while the cleanup is deleting it, so the new
    /// metadata stays but the new image goes. ImageSharp.Web's one retry finds the same metadata, so
    /// every request for that size would fail until the metadata expired.</item>
    /// </list>
    /// Reading the metadata and opening the image here, where a missing file can be answered with
    /// "not cached", covers both. A rewrite replaces both files.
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

                // Opens the image file only to prove it is there; serving opens it again.
                await using (await resolver.OpenReadAsync())
                {
                }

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
