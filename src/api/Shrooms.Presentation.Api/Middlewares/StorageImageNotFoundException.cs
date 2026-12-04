using System;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// The source of a resize request is not in storage. <see cref="StorageImageResolver"/> learns this
    /// only once ImageSharp.Web has missed its cache and asks for the bytes, too late to fall through to
    /// the next middleware, so <see cref="StorageImageNotFoundMiddleware"/> turns it into a 404.
    /// </summary>
    public class StorageImageNotFoundException : Exception
    {
        public StorageImageNotFoundException()
            : base("The stored image does not exist.")
        {
        }
    }
}
