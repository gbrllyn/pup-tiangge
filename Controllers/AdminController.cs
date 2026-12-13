using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Data;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

[Authorize(Roles = "admin")]
public sealed class AdminController(Marketplace market) : AppController(market)
{
    private static readonly string[] Sections = ["applications", "reports", "users", "products", "schedules", "logs", "categories", "areas", "sellers"];

    public IActionResult Index()
    {
        ViewData["Applications"] = Market.AdminList(Viewer, "applications", "pending", null).Take(4).ToList();
        ViewData["Reports"] = Market.AdminList(Viewer, "reports", "open", null).Take(3).ToList();
        return View(Market.AdminList(Viewer, "dashboard", null, null).Single());
    }

    public IActionResult List(string section = "applications", string? filter = null, string? q = null)
    {
        if (!Sections.Contains(section))
            return NotFound();
        ViewData["Section"] = section;
        ViewData["Filter"] = filter;
        ViewData["Query"] = q;
        return View(Market.AdminList(Viewer, section, filter, q));
    }

    [HttpGet]
    public IActionResult Application(int id) => Market.AdminApplication(Viewer, id) is { } row ? View(row) : NotFound();

    [HttpPost]
    public IActionResult Application(int id, string decision, string? note)
    {
        if (Save(() => Market.Decide(Viewer, id, decision, note)))
        {
            TempData["Success"] = "Application decision saved.";
            return RedirectToAction(nameof(List), new { section = "applications" });
        }
        ViewData["Note"] = note;
        return Market.AdminApplication(Viewer, id) is { } row ? View(row) : NotFound();
    }

    [HttpGet]
    public IActionResult Report(int id) => Market.AdminReport(Viewer, id) is { } row ? View(row) : NotFound();

    [HttpPost]
    public IActionResult Report(int id, string decision, string? note)
    {
        if (Save(() => Market.ResolveReport(Viewer, id, decision, note)))
        {
            TempData["Success"] = "Report decision recorded.";
            return RedirectToAction(nameof(List), new { section = "reports" });
        }
        ViewData["Note"] = note;
        return Market.AdminReport(Viewer, id) is { } row ? View(row) : NotFound();
    }

    [HttpPost]
    public IActionResult UserStatus(int id, bool suspend) =>
        BackWithResult(() => Market.ChangeUser(Viewer, id, suspend), "Account status updated.", nameof(List), new { section = "users" });

    [HttpGet]
    public IActionResult EditUser(int id)
    {
        var account = Market.AdminAccount(Viewer, id);
        return account is null ? NotFound() : EditUserView(account, new AdminAccountForm
        {
            FirstName = account["first_name"], LastName = account["last_name"], Email = account["email"]
        });
    }

    [HttpPost]
    public IActionResult EditUser(int id, AdminAccountForm form)
    {
        if (Save(() => Market.AdminUpdateAccount(Viewer, id, form)))
        {
            TempData["Success"] = "Account updated.";
            return RedirectToAction(nameof(List), new { section = "users" });
        }
        var account = Market.AdminAccount(Viewer, id);
        return account is null ? NotFound() : EditUserView(account, form);
    }

    private ViewResult EditUserView(Row account, AdminAccountForm form)
    {
        ViewData["Account"] = account;
        ViewData["Section"] = "users";
        return View("EditUser", form);
    }

    [HttpPost]
    public IActionResult DeleteUser(int id) =>
        BackWithResult(() => Market.AdminDeleteAccount(Viewer, id), "Account deleted.", nameof(List), new { section = "users" });

    [HttpPost]
    public IActionResult Moderate(string section, int id, bool hide)
    {
        if (section is not ("products" or "schedules"))
            return NotFound();
        return BackWithResult(() => Market.ModerateListing(Viewer, section, id, hide), "Listing updated.", nameof(List), new { section });
    }

    [HttpGet]
    public IActionResult Catalog(string section, int id = 0)
    {
        if (section is not ("categories" or "areas"))
            return NotFound();
        var row = id > 0 ? Market.AdminList(Viewer, section, null, null).FirstOrDefault(r => r.Id == id) : null;
        if (id > 0 && row is null)
            return NotFound();
        ViewData["Section"] = section;
        return View(row is null ? new ReferenceForm() : new ReferenceForm
        {
            Name = row["name"], ShortName = row["short_name"], Description = row["description"], Active = row.True("is_active")
        });
    }

    [HttpPost]
    public IActionResult Catalog(string section, int id, ReferenceForm form)
    {
        if (section is not ("categories" or "areas"))
            return NotFound();
        if (Save(() => Market.SaveReference(Viewer, section, id, form)))
        {
            TempData["Success"] = "Catalog saved.";
            return RedirectToAction(nameof(List), new { section });
        }
        ViewData["Section"] = section;
        return View(form);
    }

    [HttpPost]
    public IActionResult Qr(int id, IFormFile? image, bool remove) => BackWithResult(() =>
    {
        var upload = remove ? null : Marketplace.ValidateUpload(image) ?? throw new RuleException("Choose a QR image to upload.");
        Market.AdminQr(Viewer, id, upload);
    }, "Payment QR updated.", nameof(List), new { section = "sellers" });
}
