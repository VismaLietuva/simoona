using System;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.DependencyInjection;
using SixLabors.ImageSharp.Web.Processors;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// ImageSharp.Web: on-the-fly image resizing for /storage/* URLs that carry width/height/mode
    /// query commands. Source images are read via IStorage (local FS in dev, Azure Blob in
    /// staging/prod) through <see cref="StorageImageProvider"/>, and only on a cache miss. Resized
    /// variants are cached on the App Service's disk under &lt;ContentRoot&gt;/storage-cache for at most
    /// <see cref="CacheRetention"/>: they are mostly photos of people, so a deleted picture's copies must
    /// not stay on disk indefinitely (<see cref="StorageImageCacheCleanup"/> removes old files).
    /// </summary>
    public static class StorageImageResizing
    {
        public const string CacheFolder = "storage-cache";

        public static readonly TimeSpan CacheRetention = TimeSpan.FromDays(30);

        public static IServiceCollection AddStorageImageResizing(this IServiceCollection services, string cacheRootPath)
        {
            services.AddImageSharp(options =>
            {
                // 'mode=max|crop|pad|stretch' (master/ImageResizer.NET convention) is aliased to the
                // ImageSharp.Web command name 'rmode' so the existing frontend URLs keep working.
                var defaultOnParse = options.OnParseCommandsAsync;
                options.OnParseCommandsAsync = async context =>
                {
                    if (context.Commands.TryGetValue("mode", out var mode) && !context.Commands.Contains("rmode"))
                    {
                        context.Commands.Remove("mode");
                        context.Commands.Add("rmode", mode);
                    }

                    // Anonymous endpoint: bound the requested dimensions and the number of cache variants.
                    ResizeCommandGuard.Clamp(context.Commands);
                    if (defaultOnParse != null)
                    {
                        await defaultOnParse(context);
                    }
                };

                // An older entry is resized again, even if the cleanup has not removed it yet.
                options.CacheMaxAge = CacheRetention;

                // ImageSharp.Web sends "public, must-revalidate"; use the same header as the plain endpoint.
                options.BrowserMaxAge = StorageImageHeaders.MaxAge;
                var defaultOnPrepareResponse = options.OnPrepareResponseAsync;
                options.OnPrepareResponseAsync = async context =>
                {
                    if (defaultOnPrepareResponse != null)
                    {
                        await defaultOnPrepareResponse(context);
                    }

                    StorageImageHeaders.ApplyCacheControl(context.Response);
                };
            })
            .Configure<PhysicalFileSystemCacheOptions>(options =>
            {
                // Simoona is an API-only project with no wwwroot, so PhysicalFileSystemCache's
                // default of resolving CacheFolder against WebRootPath throws at startup. Pin
                // CacheRootPath instead, so the cache lives next to the deployed binaries.
                options.CacheRootPath = cacheRootPath;
                options.CacheFolder = CacheFolder;
            })
            .SetCache(sp => new StorageImageCache(ActivatorUtilities.CreateInstance<PhysicalFileSystemCache>(sp)))
            .SetCacheKey<StorageImageCacheKey>()
            .ClearProviders()
            .AddProvider<StorageImageProvider>()
            // Only resizing is exposed; format/quality/background commands would multiply cache variants.
            .RemoveProcessor<ResizeWebProcessor>()
            .RemoveProcessor<FormatWebProcessor>()
            .RemoveProcessor<QualityWebProcessor>()
            .RemoveProcessor<BackgroundColorWebProcessor>()
            .AddProcessor<ClampingResizeWebProcessor>();

            services.AddHostedService(sp => new StorageImageCacheCleanup(
                Path.Combine(cacheRootPath, CacheFolder),
                sp.GetRequiredService<ILogger<StorageImageCacheCleanup>>()));

            return services;
        }

        public static IApplicationBuilder UseStorageImageResizing(this IApplicationBuilder app)
        {
            app.UseMiddleware<StorageImageErrorMiddleware>();
            return app.UseImageSharp();
        }
    }
}
