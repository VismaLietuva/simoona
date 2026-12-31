using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Exceptions;
using Shrooms.Presentation.Common.Controllers;
using Shrooms.Presentation.Common.Filters;

namespace Shrooms.Premium.Presentation.Api.Controllers.Inventory
{
    [RequireFeatureFlag(FeatureFlagNames.Inventory)]
    public abstract class InventoryControllerBase : BaseController
    {
        protected async Task<IActionResult> GuardedAsync<T>(Func<Task<T>> action)
        {
            try
            {
                return Ok(await action());
            }
            catch (ValidationException e)
            {
                return Refused(e);
            }
        }

        protected async Task<IActionResult> GuardedAsync(Func<Task> action)
        {
            try
            {
                await action();
                return Ok();
            }
            catch (ValidationException e)
            {
                return Refused(e);
            }
        }

        private IActionResult Refused(ValidationException e)
        {
            return HttpMethodIsGet() && e.ErrorCode == ErrorCodes.InventoryNotFound ? NotFound() : BadRequestWithError(e);
        }

        private bool HttpMethodIsGet()
        {
            return HttpMethods.IsGet(Request.Method);
        }
    }
}
