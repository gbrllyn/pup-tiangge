using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public abstract class AppController(Marketplace marketplace) : Controller
{
    protected Marketplace Market { get; } = marketplace;
    protected int Viewer => User.AccountId();
    protected bool IsAdmin => User.IsInRole("admin");

    protected async Task<bool> Save(Func<Task> action)
    {
        if (!ModelState.IsValid)
            return false;
        try
        {
            await action();
            return true;
        }
        catch (RuleException error)
        {
            ModelState.AddModelError("", error.Message);
            return false;
        }
    }

    protected async Task<IActionResult> BackWithResult(Func<Task> action, string message, string destination, object? values = null)
    {
        if (await Save(action))
            TempData["Success"] = message;
        else
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors)
                .Select(x => string.IsNullOrWhiteSpace(x.ErrorMessage) ? "Check the submitted fields." : x.ErrorMessage));
        return RedirectToAction(destination, values);
    }
}
