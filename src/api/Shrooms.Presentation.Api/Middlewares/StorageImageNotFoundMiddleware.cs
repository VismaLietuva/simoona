using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Answers a resize request for a missing image with 404, as the plain "/storage" endpoint does.
    /// Sits directly outside UseImageSharp. ImageSharp.Web logs the failure at Debug level and rethrows.
    /// </summary>
    public class StorageImageNotFoundMiddleware
    {
        private readonly RequestDelegate _next;

        public StorageImageNotFoundMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (StorageImageNotFoundException) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }
    }
}
