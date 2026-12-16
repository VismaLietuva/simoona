using System;
using Azure.Storage.Blobs;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.Contracts.Infrastructure.ExcelGenerator;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.DailyMailingService;
using Shrooms.Infrastructure.Configuration;
using Shrooms.Infrastructure.CustomCache;
using Shrooms.Infrastructure.Email;
using Shrooms.Infrastructure.Email.Templating;
using Shrooms.Infrastructure.ExcelGenerator;
using Shrooms.Infrastructure.FeatureToggle;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Infrastructure.Storage;
using Shrooms.Infrastructure.Storage.AzureBlob;
using Shrooms.Infrastructure.Storage.FileSystem;
using Shrooms.Infrastructure.SystemClock;

namespace Shrooms.IoC.Modules
{
    public static class InfrastructureModule
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services)
        {
            services.AddSingleton<IMarkdownConverter, MarkdigMarkdownConverter>();
            services.AddScoped<IMailingService, MailingService>();
            services.AddSingleton(typeof(ICustomCache<,>), typeof(CustomCache<,>));
            services.AddScoped<IApplicationSettings, ApplicationSettings>();
            services.AddSingleton<ISystemClock, SystemClock>();
            services.AddScoped<IExcelBuilderFactory, ExcelBuilderFactory>();
            services.AddScoped<IMailTemplate, MailTemplate>();
            services.AddScoped<IDailyMailingService, DailyMailingService>();
            services.AddScoped<IJobScheduler, HangFireScheduler>();
            services.AddSingleton<IFeatureConfiguration, AlwaysEnabledFeatureConfiguration>();

            RegisterStorage(services);

            return services;
        }

        private static void RegisterStorage(IServiceCollection services)
        {
            // One client for the process: it owns the HTTP pipeline and its connections. Only resolved when
            // AzureStorage is, so local development without a connection string never builds it.
            services.AddSingleton(sp => new BlobServiceClient(
                sp.GetRequiredService<IConfiguration>().GetConnectionString(ApplicationSettings.StorageConnectionStringName)));

            services.AddScoped<IStorage>(sp =>
            {
                var settings = sp.GetRequiredService<IApplicationSettings>();
                return string.IsNullOrEmpty(settings.StorageConnectionString)
                    ? ActivatorUtilities.CreateInstance<FileSystemStorage>(sp)
                    : ActivatorUtilities.CreateInstance<AzureStorage>(sp);
            });
        }
    }
}