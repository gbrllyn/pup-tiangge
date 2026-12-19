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

    public async Task<IActionResult> Index()
    {
        ViewData["Applications"] = await Market.AdminList(Viewer, "applications", "pending", null, 4);
        ViewData["Reports"] = await Market.AdminList(Viewer, "reports", "open", null, 3);
        return View((await Market.AdminList(Viewer, "dashboard", null, null, 1)).Single());
    }

    public async Task<IActionResult> List(string section = "applications", string? filter = null, string? q = null, int page = 1, int pageSize = 25)
    {
        if (!Sections.Contains(section))
            return NotFound();
        ViewData["Section"] = section;
        ViewData["Filter"] = filter;
        ViewData["Query"] = q;
        var paging = new ListPage(page, pageSize);
        var rows = await Market.AdminList(Viewer, section, filter, q, paging.Limit, paging.Offset);
        ViewData["Pager"] = new SectionPager(paging.WithMore(rows.Count));
        return View(rows.Take(paging.Size).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> Application(int id) => await Market.AdminApplication(Viewer, id) is { } row ? View(row) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Application(int id, string decision, string? note)
    {
        if (await Save(() => Market.Decide(Viewer, id, decision, note)))
        {
            TempData["Success"] = "Application decision saved.";
            return RedirectToAction(nameof(List), new { section = "applications" });
        }
        ViewData["Note"] = note;
        return await Market.AdminApplication(Viewer, id) is { } row ? View(row) : NotFound();
    }

    [HttpGet]
    public async Task<IActionResult> Report(int id) => await Market.AdminReport(Viewer, id) is { } row ? View(row) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Report(int id, string decision, string? note)
    {
        if (await Save(() => Market.ResolveReport(Viewer, id, decision, note)))
        {
            TempData["Success"] = "Report decision recorded.";
            return RedirectToAction(nameof(List), new { section = "reports" });
        }
        ViewData["Note"] = note;
        return await Market.AdminReport(Viewer, id) is { } row ? View(row) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> UserStatus(int id, bool suspend) =>
        await BackWithResult(() => Market.ChangeUser(Viewer, id, suspend), "Account status updated.", nameof(List), new { section = "users" });

    [HttpGet]
    public async Task<IActionResult> EditUser(int id)
    {
        var account = await Market.AdminAccount(Viewer, id);
        return account is null ? NotFound() : EditUserView(account, new AdminAccountForm
        {
            FirstName = account["first_name"], LastName = account["last_name"], Email = account["email"]
        });
    }

    [HttpPost]
    public async Task<IActionResult> EditUser(int id, AdminAccountForm form)
    {
        if (await Save(() => Market.AdminUpdateAccount(Viewer, id, form)))
        {
            TempData["Success"] = "Account updated.";
            return RedirectToAction(nameof(List), new { section = "users" });
        }
        var account = await Market.AdminAccount(Viewer, id);
        return account is null ? NotFound() : EditUserView(account, form);
    }

    private ViewResult EditUserView(Row account, AdminAccountForm form)
    {
        ViewData["Account"] = account;
        ViewData["Section"] = "users";
        return View("EditUser", form);
    }

    [HttpPost]
    public async Task<IActionResult> DeleteUser(int id) =>
        await BackWithResult(() => Market.AdminDeleteAccount(Viewer, id), "Account deleted.", nameof(List), new { section = "users" });

    [HttpPost]
    public async Task<IActionResult> Moderate(string section, int id, bool hide)
    {
        if (section is not ("products" or "schedules"))
            return NotFound();
        return await BackWithResult(() => Market.ModerateListing(Viewer, section, id, hide), "Listing updated.", nameof(List), new { section });
    }

    [HttpGet]
    public async Task<IActionResult> Catalog(string section, int id = 0)
    {
        if (section is not ("categories" or "areas"))
            return NotFound();
        var row = id > 0 ? await Market.AdminReference(Viewer, section, id) : null;
        if (id > 0 && row is null)
            return NotFound();
        ViewData["Section"] = section;
        return View(row is null ? new ReferenceForm() : new ReferenceForm
        {
            Name = row["name"], ShortName = row["short_name"], Description = row["description"], Active = row.True("is_active")
        });
    }

    [HttpPost]
    public async Task<IActionResult> Catalog(string section, int id, ReferenceForm form)
    {
        if (section is not ("categories" or "areas"))
            return NotFound();
        if (await Save(() => Market.SaveReference(Viewer, section, id, form)))
        {
            TempData["Success"] = "Catalog saved.";
            return RedirectToAction(nameof(List), new { section });
        }
        ViewData["Section"] = section;
        return View(form);
    }

    [HttpPost]
    [QrUploadLimit]
    public async Task<IActionResult> Qr(int id, IFormFile? image, bool remove) => await BackWithResult(async () =>
    {
        var upload = remove ? null : await Marketplace.ValidateUpload(image, HttpContext.RequestAborted, qr: true)
            ?? throw new RuleException(Marketplace.QrError);
        await Market.AdminQr(Viewer, id, upload);
    }, "Payment QR updated.", nameof(List), new { section = "sellers" });
}
