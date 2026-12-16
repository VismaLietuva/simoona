using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Removes resized images older than <see cref="StorageImageResizing.CacheRetention"/> from the
    /// ImageSharp.Web disk cache. ImageSharp.Web never deletes cache files itself, and most of them
    /// are photos of people, so without this a deleted picture's resized copies would stay on disk
    /// for good. A removed entry is simply resized again on its next request.
    /// Runs in every instance, since each may have its own disk; on a shared disk the runs overlap
    /// harmlessly.
    /// </summary>
    public class StorageImageCacheCleanup : BackgroundService
    {
        public const string MetadataExtension = ".meta";

        private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

        private readonly string _cacheFolder;
        private readonly ILogger<StorageImageCacheCleanup> _logger;

        public StorageImageCacheCleanup(string cacheFolder, ILogger<StorageImageCacheCleanup> logger)
        {
            _cacheFolder = cacheFolder;
            _logger = logger;
        }

        /// <summary>
        /// Deletes cache entries written before <paramref name="cutoffUtc"/> and returns how many
        /// files went. The metadata file goes first: without it ImageSharp.Web treats the entry as
        /// missing and resizes again, instead of failing to open a deleted image.
        /// </summary>
        public static int DeleteEntriesOlderThan(string cacheFolder, DateTime cutoffUtc)
        {
            if (!Directory.Exists(cacheFolder))
            {
                return 0;
            }

            // One walk of the tree. Metadata files first, then the images themselves and any file left
            // behind by an interrupted write.
            var files = Directory.GetFiles(cacheFolder, "*", SearchOption.AllDirectories);
            var deleted = 0;

            foreach (var metadata in files.Where(IsMetadata))
            {
                deleted += TryDeleteIfOlder(metadata, cutoffUtc);
            }

            foreach (var file in files.Where(file => !IsMetadata(file)))
            {
                deleted += TryDeleteIfOlder(file, cutoffUtc);
            }

            return deleted;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(FirstRunDelay, stoppingToken);

                using var timer = new PeriodicTimer(Interval);
                do
                {
                    RunOnce();
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down.
            }
        }

        private void RunOnce()
        {
            try
            {
                var deleted = DeleteEntriesOlderThan(_cacheFolder, DateTime.UtcNow - StorageImageResizing.CacheRetention);
                if (deleted > 0)
                {
                    _logger.LogInformation("Removed {Count} expired files from the image cache", deleted);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not clean the image cache in {Folder}", _cacheFolder);
            }
        }

        private static bool IsMetadata(string path) => path.EndsWith(MetadataExtension, StringComparison.OrdinalIgnoreCase);

        private static int TryDeleteIfOlder(string path, DateTime cutoffUtc)
        {
            try
            {
                // A missing file reports 1601-01-01, which would count as old.
                if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) >= cutoffUtc)
                {
                    return 0;
                }

                File.Delete(path);
                return 1;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Being written or already removed by another instance; the next run gets it.
                return 0;
            }
        }
    }
}
