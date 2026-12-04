using System;
using Microsoft.AspNetCore.Http;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Response headers for "/storage/{tenant}/{filename}", plain and resized. Stored images are
    /// GUID-named and never overwritten, so a browser can keep a copy for a year without asking again.
    /// </summary>
    public static class StorageImageHeaders
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(365);

        public static readonly string CacheControl = $"public, max-age={(int)MaxAge.TotalSeconds}, immutable";

        public static void ApplyCacheControl(HttpResponse response)
        {
            response.Headers.CacheControl = CacheControl;
        }
    }
}
