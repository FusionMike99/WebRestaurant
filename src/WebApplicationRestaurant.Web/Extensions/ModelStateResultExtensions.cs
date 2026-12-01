using Microsoft.AspNetCore.Mvc.ModelBinding;
using WebApplicationRestaurant.Application.Common;

namespace WebApplicationRestaurant.Web.Extensions;

public static class ModelStateResultExtensions
{
    public static void AddResultErrors(this ModelStateDictionary modelState, Result result)
    {
        foreach (var error in result.Errors)
        {
            modelState.AddModelError(string.Empty, error);
        }
    }
}
