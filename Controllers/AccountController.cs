using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed partial class AccountController(Marketplace market, IConfiguration configuration, ILogger<AccountController> logger) : AppController(market)
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => Viewer > 0 ? RedirectToAction(nameof(Index)) :
        View(new LoginForm { ReturnUrl = returnUrl });

    [HttpPost, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Login(LoginForm form, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && await Market.Authenticate(form, cancellationToken) is { } account)
        {
            return await SignIn(account, form.ReturnUrl);
        }
        if (ModelState.IsValid)
            ModelState.AddModelError("", "Check your email and password and try again.");
        return View(form);
    }

    [HttpGet]
    public async Task<IActionResult> Register(string? returnUrl, bool seller, CancellationToken cancellationToken)
    {
        if (Viewer > 0)
            return seller && !IsAdmin ? RedirectToAction("Apply", "Seller") : RedirectToAction(nameof(Index));
        return await RegistrationView(new RegisterForm
        {
            ReturnUrl = returnUrl, Seller = seller, RegistrationKey = Guid.NewGuid()
        }, cancellationToken);
    }

    [HttpPost, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Register(RegisterForm form, CancellationToken cancellationToken)
    {
        if (Viewer > 0)
            return form.Seller && !IsAdmin ? RedirectToAction("Apply", "Seller") : RedirectToAction(nameof(Index));

        if (form.RegistrationKey == Guid.Empty)
        {
            ModelState.Remove(nameof(form.RegistrationKey));
            form.RegistrationKey = Guid.NewGuid();
        }
        if (!form.AcceptTerms)
            ModelState.AddModelError(nameof(form.AcceptTerms), "Accept the Terms of Use and Privacy Notice to create an account.");
        if (!ModelState.IsValid)
            return await RegistrationView(form, cancellationToken);

        RegistrationResult result;
        try
        {
            result = await Market.Register(form, cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(error, "Registration failed for seller form {SellerRegistration}.", form.Seller);
            Response.StatusCode = StatusCodes.Status500InternalServerError;
            ModelState.AddModelError("", "We could not create your account. Please try again.");
            return await RegistrationView(form, cancellationToken);
        }
        if (result.Account is not { } account)
        {
            ModelState.AddModelError(result.Field ?? "", result.Error!);
            return await RegistrationView(form, cancellationToken);
        }
        await HttpContext.SignInAsync(account.Principal());
        if (form.Seller)
            return RedirectToAction("Apply", "Seller");
        if (Url.IsLocalUrl(form.ReturnUrl))
            return LocalRedirect(form.ReturnUrl!);
        return RedirectToAction("Index", "Home");
    }

    private async Task<ViewResult> RegistrationView(RegisterForm form, CancellationToken cancellationToken)
    {
        if (form.Seller)
            ViewData["Categories"] = (await Market.Reference(cancellationToken)).Categories;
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
    public async Task<IActionResult> Index(int notificationPage = 1, int followingPage = 1, int pageSize = 25)
    {
        var row = await Market.Personal(Viewer);
        if (row is null)
            return NotFound();
        ViewData["Account"] = row;
        var notifications = new ListPage(notificationPage, pageSize);
        var following = new ListPage(followingPage, pageSize);
        var notices = await Market.Notifications(Viewer, notifications);
        var sellers = await Market.Following(Viewer, following);
        ViewData["Notifications"] = notices.Take(notifications.Size).ToList();
        ViewData["Following"] = sellers.Take(following.Size).ToList();
        ViewData["HasUnreadNotifications"] = notices.Any(notice => !notice.True("is_read")) ||
            await Market.HasUnreadNotifications(Viewer);
        ViewData["NotificationsPager"] = new SectionPager(notifications.WithMore(notices.Count), nameof(notificationPage), "notifications");
        ViewData["FollowingPager"] = new SectionPager(following.WithMore(sellers.Count), nameof(followingPage), "following");
        return View();
    }

    [Authorize, HttpGet]
    public async Task<IActionResult> Edit()
    {
        var row = await Market.Personal(Viewer);
        if (row is null)
            return NotFound();
        var form = new EditProfileForm
        {
            FirstName = row["first_name"],
            LastName = row["last_name"],
            Email = row["email"],
            Shop = row["shop_id"].Length > 0 ? new ShopProfileForm { Description = row["shop_description"] } : null
        };
        SetProfilePhotos(form, row);
        return View(form);
    }

    [Authorize, HttpPost, RequestSizeLimit(9 * 1024 * 1024)]
    public async Task<IActionResult> Edit(EditProfileForm form, CancellationToken cancellationToken)
    {
        if (!await Save(() => Market.UpdateAccount(Viewer, form, cancellationToken)))
        {
            var row = await Market.Personal(Viewer);
            if (row is null)
                return NotFound();
            SetProfilePhotos(form, row);
            return View(form);
        }
        TempData["Success"] = "Profile updated.";
        return RedirectToAction(nameof(Index));
    }

    private static void SetProfilePhotos(EditProfileForm form, Tiangge.Data.Row account)
    {
        form.Photos.AvatarUrl = Display.Image(account["profile_avatar_id"]);
        form.Photos.CoverUrl = Display.Image(account["profile_cover_id"]);
        if (account["shop_id"].Length == 0)
        {
            form.Shop = null;
            return;
        }
        form.Shop ??= new ShopProfileForm { Description = account["shop_description"] };
        form.Shop.Photos.AvatarUrl = Display.Image(account["shop_avatar_url"]);
        form.Shop.Photos.CoverUrl = Display.Image(account["shop_cover_url"]);
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Preferences(bool schedules, bool listings) =>
        await BackWithResult(() => Market.Preferences(Viewer, schedules, listings), "Preferences saved.", nameof(Index));

    [Authorize, HttpPost]
    public async Task<IActionResult> Read() => await BackWithResult(() => Market.ReadNotifications(Viewer), "Notifications marked as read.", nameof(Index));

    [Authorize, HttpPost]
    public async Task<IActionResult> Delete(bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm account deletion to continue.";
            return RedirectToAction(nameof(Edit));
        }
        if (!await Save(() => Market.DeleteAccount(Viewer)))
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
