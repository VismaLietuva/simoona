using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Shrooms.Presentation.Api.Filters;

namespace Shrooms.Presentation.Api.Middlewares
{
    /// <summary>
    /// Sits directly outside UseImageSharp and answers the two expected failures of a /storage request:
    /// <list type="bullet">
    /// <item>a missing image (<see cref="StorageImageNotFoundException"/>) with 404, as the plain
    /// endpoint does. ImageSharp.Web logs it at Debug level and rethrows;</item>
    /// <item>a caller that went away (the storage reads take RequestAborted) with 499 and a debug log,
    /// as <see cref="RequestAbortedExceptionFilter"/> does for controllers.</item>
    /// </list>
    /// </summary>
    public class StorageImageErrorMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<StorageImageErrorMiddleware> _logger;

        public StorageImageErrorMiddleware(RequestDelegate next, ILogger<StorageImageErrorMiddleware> logger)
        {
            _next = next;
            _logger = logger;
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
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested
                                                      && !context.Response.HasStarted
                                                      && StorageImageProvider.IsStoragePath(context.Request.Path))
            {
                _logger.LogDebug("Request {Method} {Path} was aborted by the caller", context.Request.Method, context.Request.Path);

                context.Response.Clear();
                context.Response.StatusCode = RequestAbortedExceptionFilter.ClientClosedRequest;
            }
        }
    }
}
