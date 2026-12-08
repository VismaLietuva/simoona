using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Infrastructure.Storage;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Providers;
using SixLabors.ImageSharp.Web.Resolvers;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// ImageSharp.Web image provider that fetches source images via <see cref="IStorage"/>,
    /// so the same code path works for local filesystem in dev and Azure Blob in staging/prod.
    /// Matches paths of the shape "/storage/{tenant}/{file}" (optionally prefixed with "/api/"
    /// for virtual-application hosting) and only processes when resize commands are present
    /// (<see cref="ProcessingBehavior.CommandOnly"/>) — so requests for the original file fall
    /// through to the "/storage/{tenant}/{filename}" endpoint in Program.cs.
    /// </summary>
    public class StorageImageProvider : IImageProvider
    {
        private static readonly Regex StoragePathRegex = new(
            @"^/?(?:api/)?storage/(?<tenant>[^/]+)/(?<file>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // No GIF: an animated GIF decodes to frames x canvas, so GIFs are served as stored.
        private static readonly string[] ImageExtensions =
            { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".webp" };

        // IStorage is a scoped, tenant-aware service. ImageSharp.Web registers
        // IImageProvider as a singleton, so we cannot inject IStorage via the
        // constructor — that would capture a single Storage instance and break
        // multi-tenancy. Resolve it per request inside GetAsync instead, via
        // HttpContext.RequestServices (which is the current request's scope).
        public StorageImageProvider()
        {
        }

        /// <summary>
        /// Only kick in when resize commands are on the URL — without commands the
        /// request falls through to the "/storage/{tenant}/{filename}" endpoint.
        /// </summary>
        public ProcessingBehavior ProcessingBehavior => ProcessingBehavior.CommandOnly;

        /// <summary>
        /// Whether this provider is interested in the request at all. Cheap path check
        /// before the more expensive <see cref="GetAsync"/>. Allows ImageSharp.Web to
        /// skip our provider entirely for non-storage URLs.
        /// </summary>
        public Func<HttpContext, bool> Match { get; set; } = ctx => IsStoragePath(ctx.Request.Path);

        public static bool IsStoragePath(PathString path) => StoragePathRegex.IsMatch(path.Value ?? string.Empty);

        public bool IsValidRequest(HttpContext context)
        {
            var path = context.Request.Path.Value ?? string.Empty;
            return StoragePathRegex.IsMatch(path) && HasImageExtension(path);
        }

        public async Task<IImageResolver> GetAsync(HttpContext context)
        {
            var path = context.Request.Path.Value ?? string.Empty;
            var match = StoragePathRegex.Match(path);
            if (!match.Success)
            {
                return null;
            }

            var tenant = match.Groups["tenant"].Value.ToLowerInvariant();
            var file = match.Groups["file"].Value;

            if (!BlobKeyGuard.IsSafeBlobKey(file) || !BlobKeyGuard.IsSafeContainer(tenant))
            {
                return null;
            }

            // ImageSharp runs before MultiTenancyMiddleware: check the container against configured tenants here.
            if (!MultiTenancyMiddleware.IsConfiguredTenant(context.RequestServices.GetRequiredService<IConfiguration>(), tenant))
            {
                return null;
            }

            // Per-request scoped resolution (see constructor comment).
            var storage = context.RequestServices.GetRequiredService<IStorage>();

            // Most stored images are photos of people. ImageSharp.Web calls this on every request,
            // cache hits included, and does not remember the answer, so a deleted or anonymized
            // user's picture stops being served at once, on every instance, even with resized copies
            // on disk. Only the properties are read; the bytes are fetched on a cache miss, in
            // StorageImageResolver.OpenReadAsync.
            var lastModified = await storage.GetPictureLastModifiedAsync(file, tenant, context.RequestAborted)
                ?? throw new StorageImageNotFoundException();

            // A source replaced under the same name gets its own cache entries (see StorageImageCacheKey).
            StorageImageCacheKey.SetSourceVersion(context, lastModified.Ticks);

            return new StorageImageResolver(storage, file, tenant, lastModified, context.RequestAborted);
        }

        private static bool HasImageExtension(string path)
        {
            var ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
            {
                return false;
            }

            ext = ext.ToLowerInvariant();
            foreach (var allowed in ImageExtensions)
            {
                if (ext == allowed)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// <see cref="IImageResolver"/> over a stored image that <see cref="StorageImageProvider"/> has
    /// just found in storage. The bytes are read only when ImageSharp.Web misses its cache.
    /// </summary>
    public class StorageImageResolver : IImageResolver
    {
        private readonly IStorage _storage;
        private readonly string _blobKey;
        private readonly string _container;
        private readonly DateTime _lastModifiedUtc;
        private readonly CancellationToken _requestAborted;

        public StorageImageResolver(IStorage storage, string blobKey, string container, DateTime lastModifiedUtc, CancellationToken requestAborted = default)
        {
            _storage = storage;
            _blobKey = blobKey;
            _container = container;
            _lastModifiedUtc = lastModifiedUtc;
            _requestAborted = requestAborted;
        }

        /// <summary>
        /// The source's real timestamp, so a cached copy made from another version is redone. The
        /// source length is not needed: ImageSharp.Web sends the length of the processed image.
        /// </summary>
        public Task<ImageMetadata> GetMetaDataAsync()
            => Task.FromResult(new ImageMetadata(_lastModifiedUtc, StorageImageHeaders.MaxAge, 0));

        public async Task<Stream> OpenReadAsync()
        {
            // ImageSharp.Web takes no token for the resize itself, so stop before it when the caller is gone.
            var source = await _storage.GetPictureAsync(_blobKey, _container, _requestAborted)
                ?? throw new StorageImageNotFoundException();

            // Blob download streams cannot seek; buffer so the decoder can. Uploads are capped at a few MB.
            var buffer = new MemoryStream();
            await using (source)
            {
                await source.CopyToAsync(buffer, _requestAborted);
            }

            buffer.Position = 0;
            return buffer;
        }
    }
}
