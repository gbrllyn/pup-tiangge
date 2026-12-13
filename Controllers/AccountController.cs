using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed partial class AccountController(Marketplace market, IConfiguration configuration) : AppController(market)
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => Viewer > 0 ? RedirectToAction(nameof(Index)) :
        View(new LoginForm { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Login(LoginForm form)
    {
        if (ModelState.IsValid && Market.Authenticate(form) is { } account)
        {
            return await SignIn(account, form.ReturnUrl);
        }
        if (ModelState.IsValid)
            ModelState.AddModelError("", "Check your email and password and try again.");
        return View(form);
    }

    [HttpGet]
    public IActionResult Register(string? returnUrl, bool seller = false)
    {
        if (Viewer > 0)
            return seller && !IsAdmin ? RedirectToAction("Apply", "Seller") : RedirectToAction(nameof(Index));
        return RegistrationView(new RegisterForm { ReturnUrl = returnUrl, Seller = seller });
    }

    [HttpPost]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        if (Viewer > 0)
            return RedirectToAction(nameof(Index));
        var categories = form.Seller ? Market.Reference().Categories : null;
        if (categories is not null && categories.All(category => category.Id != form.CategoryId))
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a primary category.");
        if (!ModelState.IsValid)
            return RegistrationView(form, categories);
        try
        {
            var account = Market.Register(form);
            await HttpContext.SignInAsync(account.Principal());
            if (form.Seller)
                return RedirectToAction("Apply", "Seller", new { categoryId = form.CategoryId });
            if (Url.IsLocalUrl(form.ReturnUrl))
                return LocalRedirect(form.ReturnUrl!);
            return RedirectToAction("Index", "Home");
        }
        catch (RuleException error)
        {
            ModelState.AddModelError("", error.Message);
            return RegistrationView(form, categories);
        }
    }

    private ViewResult RegistrationView(RegisterForm form, List<Tiangge.Data.Row>? categories = null)
    {
        if (form.Seller)
            ViewData["Categories"] = categories ?? Market.Reference().Categories;
        return View(nameof(Register), form);
    }

    private async Task<IActionResult> SignIn(Tiangge.Data.Row account, string? returnUrl)
    {
        await HttpContext.SignInAsync(account.Principal());
        if (account["role"] == "admin")
            return RedirectToAction("Index", "Admin");
        if (Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl!);
        return account["role"] == "seller" ? RedirectToAction("Index", "Seller") : RedirectToAction("Index", "Home");
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        await HttpContext.SignOutAsync(GoogleRegistrationScheme);
        PauseGoogleAutoSignIn();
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
        PauseGoogleAutoSignIn();
        TempData["Success"] = "Your account has been deleted.";
        return RedirectToAction("Index", "Home");
    }

    public IActionResult Denied()
    {
        Response.StatusCode = 403;
        return View();
    }
}
