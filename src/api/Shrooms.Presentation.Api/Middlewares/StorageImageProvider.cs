using System;
using System.IO;
using System.Text.RegularExpressions;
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
        public Func<HttpContext, bool> Match { get; set; } =
            ctx => StoragePathRegex.IsMatch(ctx.Request.Path.Value ?? string.Empty);

        public bool IsValidRequest(HttpContext context)
        {
            var path = context.Request.Path.Value ?? string.Empty;
            return StoragePathRegex.IsMatch(path) && HasImageExtension(path);
        }

        public Task<IImageResolver> GetAsync(HttpContext context)
        {
            var path = context.Request.Path.Value ?? string.Empty;
            var match = StoragePathRegex.Match(path);
            if (!match.Success)
            {
                return Task.FromResult<IImageResolver>(null);
            }

            var tenant = match.Groups["tenant"].Value.ToLowerInvariant();
            var file = match.Groups["file"].Value;

            if (!BlobKeyGuard.IsSafeBlobKey(file) || !BlobKeyGuard.IsSafeContainer(tenant))
            {
                return Task.FromResult<IImageResolver>(null);
            }

            // ImageSharp runs before MultiTenancyMiddleware: check the container against configured tenants here.
            if (!MultiTenancyMiddleware.IsConfiguredTenant(context.RequestServices.GetRequiredService<IConfiguration>(), tenant))
            {
                return Task.FromResult<IImageResolver>(null);
            }

            // Per-request scoped resolution (see constructor comment). Nothing is read here:
            // ImageSharp.Web asks for the resolver before it looks in its cache, so the source's
            // bytes are fetched only on a cache miss, in StorageImageResolver.OpenReadAsync.
            var storage = context.RequestServices.GetRequiredService<IStorage>();

            return Task.FromResult<IImageResolver>(new StorageImageResolver(storage, file, tenant));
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
    /// <see cref="IImageResolver"/> over a stored image. Every request checks that the source still
    /// exists (one properties request, no content; ImageSharp.Web keeps the answer for 30 seconds
    /// per URL), so a deleted picture stops being served even when resized copies are on disk. The
    /// bytes are read only when ImageSharp.Web misses its cache.
    /// </summary>
    public class StorageImageResolver : IImageResolver
    {
        private readonly IStorage _storage;
        private readonly string _blobKey;
        private readonly string _container;

        public StorageImageResolver(IStorage storage, string blobKey, string container)
        {
            _storage = storage;
            _blobKey = blobKey;
            _container = container;
        }

        /// <summary>
        /// The source's real timestamp, so a cached copy made from another version is redone. The
        /// source length is not needed: ImageSharp.Web sends the length of the processed image.
        /// </summary>
        public async Task<ImageMetadata> GetMetaDataAsync()
        {
            var lastModified = await _storage.GetPictureLastModifiedAsync(_blobKey, _container)
                ?? throw new StorageImageNotFoundException();

            return new ImageMetadata(lastModified, StorageImageHeaders.MaxAge, 0);
        }

        public async Task<Stream> OpenReadAsync()
        {
            var source = await _storage.GetPictureAsync(_blobKey, _container)
                ?? throw new StorageImageNotFoundException();

            // Blob download streams cannot seek; buffer so the decoder can. Uploads are capped at a few MB.
            var buffer = new MemoryStream();
            await using (source)
            {
                await source.CopyToAsync(buffer);
            }

            buffer.Position = 0;
            return buffer;
        }
    }
}
