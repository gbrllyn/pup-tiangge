using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed class AccountController(Marketplace market) : AppController(market)
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => Viewer > 0 ? RedirectToAction(nameof(Index)) :
        View(new LoginForm { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Login(LoginForm form)
    {
        if (ModelState.IsValid && Market.Authenticate(form) is { } account)
        {
            await HttpContext.SignInAsync(account.Principal());
            if (Url.IsLocalUrl(form.ReturnUrl))
                return LocalRedirect(form.ReturnUrl!);
            return account["role"] switch
            {
                "admin" => RedirectToAction("Index", "Admin"),
                "seller" => RedirectToAction("Index", "Seller"),
                _ => RedirectToAction("Index", "Home")
            };
        }
        if (ModelState.IsValid)
            ModelState.AddModelError("", "Check your email and password and try again.");
        return View(form);
    }

    [HttpGet]
    public IActionResult Register(string? returnUrl) => Viewer > 0 ? RedirectToAction(nameof(Index)) :
        View(new RegisterForm { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        if (!ModelState.IsValid)
            return View(form);
        try
        {
            var account = Market.Register(form);
            await HttpContext.SignInAsync(account.Principal());
            if (Url.IsLocalUrl(form.ReturnUrl))
                return LocalRedirect(form.ReturnUrl!);
            return RedirectToAction("Index", "Home");
        }
        catch (RuleException error)
        {
            ModelState.AddModelError("", error.Message);
            return View(form);
        }
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    [Authorize]
    public IActionResult Index()
    {
        var row = Market.Personal(Viewer);
        if (row is null)
            return NotFound();
        ViewData["Account"] = row;
        ViewData["Notifications"] = Market.Notifications(Viewer);
        ViewData["Following"] = Market.Following(Viewer);
        return View();
    }

    [Authorize, HttpGet]
    public IActionResult Edit()
    {
        var row = Market.Personal(Viewer);
        return row is null ? NotFound() : View(new ProfileForm { FirstName = row["first_name"], LastName = row["last_name"], Email = row["email"] });
    }

    [Authorize, HttpPost]
    public IActionResult Edit(ProfileForm form)
    {
        if (!Save(() => Market.UpdateAccount(Viewer, form)))
            return View(form);
        TempData["Success"] = "Account updated.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize, HttpPost]
    public IActionResult Preferences(bool schedules, bool listings) =>
        BackWithResult(() => Market.Preferences(Viewer, schedules, listings), "Preferences saved.", nameof(Index));

    [Authorize, HttpPost]
    public IActionResult Read() => BackWithResult(() => Market.ReadNotifications(Viewer), "Notifications marked as read.", nameof(Index));

    [Authorize, HttpPost]
    public async Task<IActionResult> Delete(bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm account deletion to continue.";
            return RedirectToAction(nameof(Edit));
        }
        if (!Save(() => Market.DeleteAccount(Viewer)))
        {
            TempData["Error"] = "This account cannot be deleted here.";
            return RedirectToAction(nameof(Edit));
        }
        await HttpContext.SignOutAsync();
        TempData["Success"] = "Your account has been deleted.";
        return RedirectToAction("Index", "Home");
    }

    public IActionResult Denied()
    {
        Response.StatusCode = 403;
        return View();
    }
}
