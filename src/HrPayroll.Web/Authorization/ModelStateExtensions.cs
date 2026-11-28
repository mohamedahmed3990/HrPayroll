using HrPayroll.BLL.Common;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Authorization;

public static class ModelStateExtensions
{
    /// <summary>Adds service errors to ModelState, localizing the ones that are resource keys ("Err_...").</summary>
    public static void AddResultErrors(this ModelStateDictionary modelState, OperationResult result,
                                       IStringLocalizer localizer, string key = "")
    {
        foreach (var error in result.Errors)
            modelState.AddModelError(key, error.StartsWith("Err_", StringComparison.Ordinal) ? localizer[error].Value : error);
    }
}
