using System;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.Infrastructure.FireAndForget;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class AsyncRunnerTests
    {
        private const string Tenant = "tenant";
        private const string OrganizationId = "7";

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private ILogger<AsyncRunner> _logger;
        private ServiceProvider _provider;
        private IHttpContextAccessor _httpContextAccessor;
        private IAsyncRunner _sut;

        [SetUp]
        public void SetUp()
        {
            _logger = Substitute.For<ILogger<AsyncRunner>>();

            _provider = new ServiceCollection()
                .AddHttpContextAccessor()
                .AddSingleton(_logger)
                .AddScoped<ITenantNameContainer, TenantNameContainer>()
                .AddScoped<IAsyncRunner, AsyncRunner>()
                .AddScoped<BackgroundWork>()
                .BuildServiceProvider();

            _httpContextAccessor = _provider.GetRequiredService<IHttpContextAccessor>();
            _sut = _provider.GetRequiredService<IAsyncRunner>();
        }

        [TearDown]
        public async Task TearDown()
        {
            await _provider.DisposeAsync();
        }

        [Test]
        public async Task Run_InRequest_WorkDoesNotSeeTheRequestContext()
        {
            var request = StartRequest();

            var seen = await RunAsync(work => work.HttpContext);

            Assert.That(seen, Is.Not.SameAs(request));
            Assert.That(seen.GetEndpoint(), Is.Null, "Razor renders with the request's services when there is an endpoint");
        }

        [Test]
        public async Task Run_InRequest_WorkResolvesRequestServicesFromItsOwnScope()
        {
            StartRequest();

            var (fromContext, own) = await RunAsync(work => (work.HttpContext.RequestServices.GetService<BackgroundWork>(), work));

            Assert.That(fromContext, Is.SameAs(own));
        }

        [Test]
        public async Task Run_InRequest_TheRequestKeepsItsContext()
        {
            var request = StartRequest();

            await RunAsync(work => work.HttpContext);

            Assert.That(_httpContextAccessor.HttpContext, Is.SameAs(request));
        }

        // Repositories filter by this claim, and saves are audited with the user id.
        [Test]
        public async Task Run_RequestEndsBeforeTheWorkReadsTheUser_WorkStillSeesTheSignedInUser()
        {
            StartRequest();
            var requestEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var organizationId = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            _sut.Run<BackgroundWork>(
                async work =>
                {
                    await requestEnded.Task;
                    organizationId.SetResult(work.OrganizationId);
                },
                Tenant);

            _httpContextAccessor.HttpContext = null;
            requestEnded.SetResult();

            Assert.That(await organizationId.Task.WaitAsync(Timeout), Is.EqualTo(OrganizationId));
        }

        [Test]
        public async Task Run_FromBackgroundWork_NestedWorkSeesTheSignedInUserAndTenant()
        {
            StartRequest();
            var nested = new TaskCompletionSource<(string, string)>(TaskCreationOptions.RunContinuationsAsynchronously);

            _sut.Run<IAsyncRunner>(
                runner =>
                {
                    runner.Run<BackgroundWork>(
                        work =>
                        {
                            nested.SetResult((work.OrganizationId, work.TenantName));
                            return Task.CompletedTask;
                        },
                        Tenant);
                    return Task.CompletedTask;
                },
                Tenant);

            Assert.That(await nested.Task.WaitAsync(Timeout), Is.EqualTo((OrganizationId, Tenant)));
        }

        [Test]
        public async Task Run_InRequest_WorkGetsTheTenantItWasStartedWith()
        {
            StartRequest();

            Assert.That(await RunAsync(work => work.TenantName), Is.EqualTo(Tenant));
        }

        [Test]
        public async Task Run_WithoutRequest_WorkGetsTheTenantAndNoHttpContext()
        {
            var (tenantName, httpContext) = await RunAsync(work => (work.TenantName, work.HttpContext));

            Assert.That(tenantName, Is.EqualTo(Tenant));
            Assert.That(httpContext, Is.Null);
        }

        [Test]
        public async Task Run_InActivity_WorkStaysInTheSameTrace()
        {
            using var activity = new Activity("request").Start();

            Assert.That(await RunAsync(_ => Activity.Current?.TraceId), Is.EqualTo(activity.TraceId));
        }

        [Test]
        public async Task Run_WorkThrows_LogsTheError()
        {
            var logged = WhenErrorIsLogged();

            _sut.Run<BackgroundWork>(_ => throw new InvalidOperationException("broken"), Tenant);

            Assert.That((await logged.WaitAsync(Timeout)).Message, Is.EqualTo("broken"));
        }

        [Test]
        public async Task Run_ServiceCannotBeResolved_LogsTheError()
        {
            var logged = WhenErrorIsLogged();

            _sut.Run<IMailingService>(_ => Task.CompletedTask, Tenant);

            Assert.That(await logged.WaitAsync(Timeout), Is.InstanceOf<InvalidOperationException>());
        }

        private HttpContext StartRequest()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(WebApiConstants.ClaimOrganizationId, OrganizationId)], "test"));
            var context = new DefaultHttpContext { User = user, RequestServices = _provider };
            context.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "test"));
            _httpContextAccessor.HttpContext = context;

            return context;
        }

        private Task<TResult> RunAsync<TResult>(Func<BackgroundWork, TResult> read)
        {
            var result = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            _sut.Run<BackgroundWork>(
                work =>
                {
                    result.SetResult(read(work));
                    return Task.CompletedTask;
                },
                Tenant);

            return result.Task.WaitAsync(Timeout);
        }

        private Task<Exception> WhenErrorIsLogged()
        {
            var logged = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            _logger
                .When(logger => logger.Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<Arg.AnyType>(), Arg.Any<Exception>(), Arg.Any<Func<Arg.AnyType, Exception, string>>()))
                .Do(call => logged.TrySetResult(call.Arg<Exception>()));

            return logged.Task;
        }

        private sealed class BackgroundWork(IHttpContextAccessor httpContextAccessor, ITenantNameContainer tenantNameContainer)
        {
            public HttpContext HttpContext => httpContextAccessor.HttpContext;

            public string TenantName => tenantNameContainer.TenantName;

            public string OrganizationId => HttpContext?.User.FindFirst(WebApiConstants.ClaimOrganizationId)?.Value;
        }
    }
}
