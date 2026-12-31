using System;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.Infrastructure;

namespace Shrooms.Infrastructure.FireAndForget
{
    public class AsyncRunner : IAsyncRunner
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public AsyncRunner(IServiceScopeFactory scopeFactory, IHttpContextAccessor httpContextAccessor)
        {
            _scopeFactory = scopeFactory;
            _httpContextAccessor = httpContextAccessor;
        }

        public void Run<T>(Func<T, Task> action, string tenantName)
        {
            var user = _httpContextAccessor.HttpContext?.User;
            var activity = Activity.Current;

            // The work can outlive the request, whose HttpContext and services are disposed when the response is sent.
            // Without this the task inherits that HttpContext, and Razor renders emails with its services.
            // Replacing the inherited HttpContext inside the task is not enough: that also clears it for the request.
            using (ExecutionContext.SuppressFlow())
            {
                Task.Run(() => RunInScopeAsync(action, tenantName, user, activity));
            }
        }

        private async Task RunInScopeAsync<T>(Func<T, Task> action, string tenantName, ClaimsPrincipal user, Activity activity)
        {
            // Keeps the work's telemetry in the request's trace.
            Activity.Current = activity;

            using var scope = _scopeFactory.CreateScope();

            if (user != null)
            {
                // Repositories filter by the user's organization, and saves are audited with the user's id.
                // There is no endpoint, so Razor uses its own scope.
                _httpContextAccessor.HttpContext = new DefaultHttpContext
                {
                    User = user,
                    RequestServices = scope.ServiceProvider
                };
            }

            var tenantContainer = scope.ServiceProvider.GetService<ITenantNameContainer>();
            if (tenantContainer != null)
            {
                tenantContainer.TenantName = tenantName;
            }

            var logger = scope.ServiceProvider.GetService<ILogger<AsyncRunner>>();
            try
            {
                var service = scope.ServiceProvider.GetRequiredService<T>();
                await action(service);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, ex.Message);
            }
        }
    }
}
