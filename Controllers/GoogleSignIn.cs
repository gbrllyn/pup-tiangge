using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed partial class AccountController
{
    internal const string GoogleRegistrationScheme = "GoogleRegistration";
    public const string PauseGoogleCookie = "Tiangge.GooglePaused";
    public static string GoogleNonce(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    [HttpPost]
    public async Task<IActionResult> GoogleSignIn(string? credential, string? returnUrl, CancellationToken cancellationToken)
    {
        var clientId = configuration["Authentication:Google:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
            return NotFound();
        if (Viewer > 0 && IsAdmin)
            return Forbid();
        if (string.IsNullOrWhiteSpace(credential) || credential.Length > 8192)
            return GoogleFailure("Google sign-in could not be verified. Try again.", returnUrl);

        GoogleJsonWebSignature.Payload identity;
        try
        {
            identity = await GoogleJsonWebSignature.ValidateAsync(credential,
                new GoogleJsonWebSignature.ValidationSettings { Audience = [clientId] }).WaitAsync(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is InvalidJwtException or HttpRequestException or TaskCanceledException)
        {
            return GoogleFailure("Google sign-in could not be verified. Try again.", returnUrl);
        }

        var form = await Request.ReadFormAsync(cancellationToken);
        if (identity.Nonce != GoogleNonce(form["__RequestVerificationToken"].ToString()) ||
            string.IsNullOrWhiteSpace(identity.Subject) || !identity.EmailVerified ||
            string.IsNullOrWhiteSpace(identity.Email) || identity.Email.Length > 100 ||
            !new EmailAddressAttribute().IsValid(identity.Email) ||
            (!identity.Email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(identity.HostedDomain)))
            return GoogleFailure("Use a verified Gmail or Google Workspace account to continue.", returnUrl);

        if (Viewer > 0)
            return await BackWithResult(() => Market.ConnectGoogle(Viewer, identity.Subject, identity.Email),
                "Google account connected.", nameof(Index));

        var account = await Market.GoogleAccount(identity.Subject);
        if (account is not null)
        {
            if (account["status"] != "active" || account["role"] == "admin")
                return GoogleFailure("Google sign-in is unavailable for this account.", returnUrl);
            Response.Cookies.Delete(PauseGoogleCookie);
            return await SignIn(account, returnUrl);
        }
        if (await Market.AccountEmailExists(identity.Email))
            return GoogleFailure("Log in with your Tiangge password, then connect Google from your profile.", returnUrl);

        var claims = new Claim[]
        {
            new(ClaimTypes.NameIdentifier, identity.Subject),
            new(ClaimTypes.Email, identity.Email),
            new(ClaimTypes.GivenName, GoogleName(identity.GivenName, identity.Email.Split('@')[0])),
            new(ClaimTypes.Surname, GoogleName(identity.FamilyName, ""))
        };
        await HttpContext.SignInAsync(GoogleRegistrationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, GoogleRegistrationScheme)),
            new AuthenticationProperties { RedirectUri = Url.IsLocalUrl(returnUrl) ? returnUrl : null });
        return RedirectToAction(nameof(GoogleRegister));
    }

    [HttpGet]
    public async Task<IActionResult> GoogleRegister()
    {
        if (Viewer > 0)
            return RedirectToAction(nameof(Index));
        var pending = await HttpContext.AuthenticateAsync(GoogleRegistrationScheme);
        if (!pending.Succeeded)
            return GoogleFailure("Start Google sign-in again to create your account.");
        ViewData["GoogleEmail"] = pending.Principal!.FindFirstValue(ClaimTypes.Email);
        return View(new GoogleRegistrationForm
        {
            FirstName = pending.Principal!.FindFirstValue(ClaimTypes.GivenName)!,
            LastName = pending.Principal.FindFirstValue(ClaimTypes.Surname)!
        });
    }

    [HttpPost]
    public async Task<IActionResult> GoogleRegister(GoogleRegistrationForm form)
    {
        if (Viewer > 0)
            return RedirectToAction(nameof(Index));
        var pending = await HttpContext.AuthenticateAsync(GoogleRegistrationScheme);
        if (!pending.Succeeded)
            return GoogleFailure("Start Google sign-in again to create your account.");
        var identity = pending.Principal!;
        var email = identity.FindFirstValue(ClaimTypes.Email)!;
        ViewData["GoogleEmail"] = email;
        if (!form.AcceptTerms)
            ModelState.AddModelError("", "Accept the Terms of Use and Privacy Notice to create an account.");
        if (!ModelState.IsValid)
            return View(form);

        try
        {
            var account = await Market.RegisterGoogle(identity.FindFirstValue(ClaimTypes.NameIdentifier)!, email,
                form.FirstName.Trim(), form.LastName.Trim());
            await HttpContext.SignOutAsync(GoogleRegistrationScheme);
            Response.Cookies.Delete(PauseGoogleCookie);
            return await SignIn(account, pending.Properties?.RedirectUri);
        }
        catch (RuleException error)
        {
            await HttpContext.SignOutAsync(GoogleRegistrationScheme);
            return GoogleFailure(error.Message, pending.Properties?.RedirectUri);
        }
    }

    private IActionResult GoogleFailure(string message, string? returnUrl = null)
    {
        PauseGoogleAutoSignIn();
        TempData["Error"] = message;
        return Viewer > 0 ? RedirectToAction(nameof(Index)) :
            RedirectToAction(nameof(Login), new { returnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null });
    }

    private void PauseGoogleAutoSignIn() => Response.Cookies.Append(PauseGoogleCookie, "1", new CookieOptions
    {
        HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, MaxAge = TimeSpan.FromDays(30), Path = "/"
    });

    private static string GoogleName(string? name, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        return value.Length <= 50 ? value : value[..(char.IsHighSurrogate(value[49]) ? 49 : 50)];
    }
}
