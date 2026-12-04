using System;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// The source of a resize request is not in storage. Thrown by <see cref="StorageImageProvider"/>
    /// (instead of falling through to the plain endpoint, which would ask storage again) and by
    /// <see cref="StorageImageResolver"/> when the source goes between the check and the download.
    /// <see cref="StorageImageNotFoundMiddleware"/> turns it into a 404.
    /// </summary>
    public class StorageImageNotFoundException : Exception
    {
        public StorageImageNotFoundException()
            : base("The stored image does not exist.")
        {
        }
    }
}
