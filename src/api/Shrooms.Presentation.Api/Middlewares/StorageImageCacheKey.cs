using System.Globalization;
using Microsoft.AspNetCore.Http;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Commands;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// The default ImageSharp.Web cache key (relative URL + commands) plus the source's last-modified
    /// time, which <see cref="StorageImageProvider"/> reads on every request. A source replaced under
    /// the same name then gets new cache entries straight away. Without it ImageSharp.Web would keep
    /// serving the old resize for up to 30 seconds, because it remembers source metadata per key.
    /// Simoona's own uploads always use a new name, so this only matters for blobs replaced outside
    /// the app.
    /// </summary>
    public class StorageImageCacheKey : ICacheKey
    {
        public const string SourceVersionItem = "Simoona.StorageImage.SourceVersion";

        private readonly ICacheKey _inner = new UriRelativeLowerInvariantCacheKey();

        public static void SetSourceVersion(HttpContext context, long version)
        {
            context.Items[SourceVersionItem] = version;
        }

        public string Create(HttpContext context, CommandCollection commands)
        {
            var key = _inner.Create(context, commands);

            return context.Items.TryGetValue(SourceVersionItem, out var version) && version is long ticks
                ? key + "#v=" + ticks.ToString(CultureInfo.InvariantCulture)
                : key;
        }
    }
}
