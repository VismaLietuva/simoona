using Microsoft.Extensions.DependencyInjection;
using Shrooms.Premium.Domain.Services.Inventory;

namespace Shrooms.Premium.IoC.Modules
{
    public static class InventoryModule
    {
        public static IServiceCollection AddPremiumInventory(this IServiceCollection services)
        {
            services.AddScoped<IInventoryAssetService, InventoryAssetService>();
            services.AddScoped<IInventorySetupService, InventorySetupService>();
            services.AddScoped<IInventoryImportService, InventoryImportService>();
            return services;
        }
    }
}
