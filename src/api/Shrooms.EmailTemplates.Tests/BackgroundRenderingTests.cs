using System.Collections;
using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.Infrastructure.Email.Templating;
using Shrooms.Infrastructure.FireAndForget;

namespace Shrooms.EmailTemplates.Tests
{
    [TestFixture]
    public class BackgroundRenderingTests
    {
        private const int EmployeeCount = 200;

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

        // Runs on a real server, because the server decides when the request's services are disposed.
        [Test]
        public async Task Run_RequestEndsWhileTheEmailIsRendering_TheEmailIsStillRendered()
        {
            var requestEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var renderingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var outcome = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            var appSettings = Substitute.For<IApplicationSettings>();
            appSettings.ClientUrl.Returns("https://app.simoona.example.com/");

            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddSingleton(appSettings);
            builder.Services.AddScoped<IMailTemplate, MailTemplate>();
            builder.Services.AddScoped<IAsyncRunner, AsyncRunner>();
            builder.Services.AddScoped<ITenantNameContainer, TenantNameContainer>();
            builder.Services.AddScoped(_ => new RequestEndSignal(requestEnded));
            builder.Services.AddRazorTemplating();

            await using var app = builder.Build();

            app.MapGet("/", async (IAsyncRunner runner, RequestEndSignal _) =>
            {
                var viewModel = new BirthdaysNotificationTemplateViewModel(
                    new PausingEmployees(renderingStarted, requestEnded.Task),
                    "https://simoona.example.com/settings");

                runner.Run<IMailTemplate>(
                    async mailTemplate =>
                    {
                        try
                        {
                            outcome.SetResult(await mailTemplate.GenerateAsync(viewModel, EmailTemplateCacheKeys.BirthdaysNotification));
                        }
                        catch (Exception ex)
                        {
                            outcome.SetException(ex);
                        }
                    },
                    "tenant");

                await renderingStarted.Task.WaitAsync(Timeout);
            });

            await app.StartAsync();

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            using var response = await client.GetAsync("/");
            response.EnsureSuccessStatusCode();

            var html = await outcome.Task.WaitAsync(Timeout);

            Assert.That(html, Does.Contain($"Employee {EmployeeCount}<"));
            Assert.That(html, Does.Contain("Update your notification preferences"), "layout was not applied");
        }

        // Created before the services Razor uses, so it is disposed after them.
        private sealed class RequestEndSignal(TaskCompletionSource requestEnded) : IDisposable
        {
            public void Dispose()
            {
                requestEnded.TrySetResult();
            }
        }

        // Holds the template in its loop until the request is over.
        private sealed class PausingEmployees : Collection<BirthdaysNotificationEmployeeViewModel>, IEnumerable<BirthdaysNotificationEmployeeViewModel>
        {
            private readonly TaskCompletionSource _renderingStarted;
            private readonly Task _requestEnded;

            public PausingEmployees(TaskCompletionSource renderingStarted, Task requestEnded)
            {
                _renderingStarted = renderingStarted;
                _requestEnded = requestEnded;

                // Enough rows that Razor asks for another buffer page after the pause.
                for (var i = 1; i <= EmployeeCount; i++)
                {
                    Add(new BirthdaysNotificationEmployeeViewModel { FullName = $"Employee {i}", ProfileUrl = $"https://simoona.example.com/profile/{i}" });
                }
            }

            IEnumerator<BirthdaysNotificationEmployeeViewModel> IEnumerable<BirthdaysNotificationEmployeeViewModel>.GetEnumerator()
            {
                _renderingStarted.TrySetResult();

                if (!_requestEnded.Wait(Timeout))
                {
                    throw new TimeoutException("The request did not end.");
                }

                return GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
}
