using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Tiangge.Services;

namespace Tiangge.Controllers;

// Reject large browser uploads before antiforgery tries to parse the multipart body.
// Allow room for the boundary, token and fields. The action checks the exact file size.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class QrUploadLimitAttribute : Attribute, IAsyncAuthorizationFilter, IOrderedFilter
{
    public int Order => 900;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        if (http.Request.ContentLength is not > Marketplace.QrLimit + 64 * 1024)
            return;

        // Drain bounded uploads without buffering them so the client receives the redirect
        // even if it is still sending data. Larger requests stay subject to transport limits.
        const int drainLimit = 16 * 1024 * 1024;
        var size = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (http.Request.ContentLength <= drainLimit && size is { IsReadOnly: false })
        {
            size.MaxRequestBodySize = drainLimit;
            await http.Request.Body.CopyToAsync(Stream.Null, http.RequestAborted);
        }

        var temp = http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);
        temp["Error"] = Marketplace.QrError;
        temp.Save();
        context.Result = context.RouteData.Values["controller"] as string == "Admin"
            ? new RedirectToActionResult(nameof(AdminController.List), "Admin", new { section = "sellers" })
            : new RedirectToActionResult(nameof(SellerController.Store), "Seller", null);
    }
}
