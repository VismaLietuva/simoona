using System;
using Microsoft.AspNetCore.Http;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Response headers for "/storage/{tenant}/{filename}", plain and resized. Most stored images are
    /// photos of people, so they stay out of shared caches (proxies, CDNs) and a browser keeps its copy
    /// for a day only: a deleted or replaced picture stops showing within a day on colleagues' screens.
    /// </summary>
    public static class StorageImageHeaders
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

        public static readonly string CacheControl = $"private, max-age={(int)MaxAge.TotalSeconds}";

        public static void ApplyCacheControl(HttpResponse response)
        {
            response.Headers.CacheControl = CacheControl;
        }
    }
}
