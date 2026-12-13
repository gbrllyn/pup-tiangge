using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

[Authorize]
public sealed class SellerController(Marketplace market) : AppController(market)
{
    private const string Member = "buyer,seller";

    [Authorize(Roles = Member)]
    public async Task<IActionResult> Index(int page = 1, int pageSize = 25)
    {
        var paging = new ListPage(page, pageSize);
        var dashboard = await Market.Dashboard(Viewer, history: paging);
        ViewData["LatestApplication"] = paging.Page == 1
            ? dashboard.Applications.FirstOrDefault()
            : (await Market.Dashboard(Viewer, history: new ListPage(1, 1), storeOnly: true)).Applications.FirstOrDefault();
        ViewData["Pager"] = new SectionPager(paging.WithMore(dashboard.Applications.Count));
        return View(dashboard with { Applications = dashboard.Applications.Take(paging.Size).ToList() });
    }

    [Authorize(Roles = Member), HttpGet]
    public async Task<IActionResult> Apply(int? categoryId)
    {
        var application = await Market.CurrentApplication(Viewer);
        if (application?["status"] == "pending")
            return RedirectToAction(nameof(Index));
        var store = await Market.Store(Viewer);
        await SetApplication(application);
        if (store.CategoryId == 0 && categoryId is int selected &&
            ((List<Tiangge.Data.Row>)ViewData["Categories"]!).Any(category => category.Id == selected))
            store.CategoryId = selected;
        return View(new ApplicationForm
        {
            BusinessName = store.BusinessName, CategoryId = store.CategoryId, Description = store.Description,
            Contact = store.Contact, Facebook = store.Facebook, Instagram = store.Instagram, TikTok = store.TikTok,
            PermitNumber = application?["permit_number"],
            ValidFrom = DateOnly.TryParse(application?["valid_from"], out var from) ? from : null,
            ValidUntil = DateOnly.TryParse(application?["valid_until"], out var until) ? until : null
        });
    }

    [Authorize(Roles = Member), HttpPost]
    public async Task<IActionResult> Apply(ApplicationForm form)
    {
        var renewal = User.IsInRole("seller");
        if (renewal)
            foreach (var field in new[] { "BusinessName", "CategoryId", "Description", "Contact", "Facebook", "Instagram", "TikTok" })
                ModelState.Remove(field);
        if (await Save(async () => await Market.Apply(Viewer, form, await Marketplace.ValidateUpload(form.Permit, HttpContext.RequestAborted, true),
                renewal ? null : await Marketplace.ValidateUpload(form.Avatar, HttpContext.RequestAborted), renewal ? null : await Marketplace.ValidateUpload(form.Cover, HttpContext.RequestAborted))))
        {
            TempData["Success"] = form.Draft ? "Application draft saved." : "Application submitted.";
            return RedirectToAction(nameof(Index));
        }
        await SetApplication(await Market.CurrentApplication(Viewer));
        return View(form);
    }

    private async Task SetApplication(Tiangge.Data.Row? application)
    {
        ViewData["Categories"] = (await Market.Reference()).Categories;
        ViewData["Renewal"] = User.IsInRole("seller");
        ViewData["Existing"] = application;
    }

    [Authorize(Roles = "seller")]
    public Task<IActionResult> Products(int page = 1, int pageSize = 25) => Inventory("products", page, pageSize);

    [Authorize(Roles = "seller")]
    public Task<IActionResult> Schedules(int page = 1, int pageSize = 25) => Inventory("schedules", page, pageSize);

    private async Task<IActionResult> Inventory(string section, int page, int pageSize)
    {
        var paging = new ListPage(page, pageSize);
        var dashboard = await Market.Dashboard(Viewer, inventory: section, paging: paging);
        var products = section == "products";
        ViewData["Pager"] = new SectionPager(paging.WithMore(products ? dashboard.Products.Count : dashboard.Schedules.Count));
        return View(products ? nameof(Products) : nameof(Schedules), dashboard with
        {
            Products = dashboard.Products.Take(paging.Size).ToList(),
            Schedules = dashboard.Schedules.Take(paging.Size).ToList()
        });
    }

    [Authorize(Roles = "seller"), HttpGet]
    public async Task<IActionResult> Product(int id = 0)
    {
        var item = id > 0 ? await Market.OwnProduct(Viewer, id) : null;
        if (id > 0 && item is null)
            return NotFound();
        ViewData["Categories"] = (await Market.Reference()).Categories;
        ViewData["Item"] = item;
        ViewData["Gallery"] = await Market.OwnGallery(Viewer, id);
        return View(item is null ? new ProductForm() : new ProductForm
        {
            CategoryId = item.Int("category_id"), Name = item["name"], Description = item["description"],
            Price = item.Money("price"), Availability = item["availability"]
        });
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> Product(int id, ProductForm form)
    {
        if (form.Gallery.Length > 2)
            ModelState.AddModelError(nameof(form.Gallery), "Choose up to two additional photos.");
        if (await Save(async () => await Market.SaveProduct(Viewer, id, form, await Marketplace.ValidateUpload(form.Image, HttpContext.RequestAborted),
                await ReadGallery(form.Gallery))))
        {
            TempData["Success"] = id == 0 ? "Product published." : "Product updated.";
            return RedirectToAction(nameof(Products));
        }
        ViewData["Categories"] = (await Market.Reference()).Categories;
        ViewData["Item"] = id > 0 ? await Market.OwnProduct(Viewer, id) : null;
        ViewData["Gallery"] = await Market.OwnGallery(Viewer, id);
        return View(form);
    }

    private async Task<List<Upload>> ReadGallery(IFormFile[] files)
    {
        var gallery = new List<Upload>(files.Length);
        foreach (var file in files)
            if (await Marketplace.ValidateUpload(file, HttpContext.RequestAborted) is { } upload)
                gallery.Add(upload);
        return gallery;
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> RemoveProduct(int id) =>
        await BackWithResult(() => Market.RemoveProduct(Viewer, id), "Product removed.", nameof(Products));

    [Authorize(Roles = "seller"), HttpGet]
    public async Task<IActionResult> Schedule(int id = 0)
    {
        var (item, products) = id > 0 ? await Market.OwnSchedule(Viewer, id) : (null, []);
        if (id > 0 && item is null)
            return NotFound();
        await SetSchedule(item);
        return View(item is null ? new ScheduleForm { SellDate = Marketplace.CampusToday() } : new ScheduleForm
        {
            AreaId = item.Int("area_id"), SellDate = DateOnly.Parse(item["sell_date"]),
            StartTime = TimeOnly.Parse(item["start_time"]), EndTime = TimeOnly.Parse(item["end_time"]),
            Status = item["status"], Stall = item["stall_label"], Location = item["location_note"],
            Announcement = item["announcement_text"], ProductIds = products
        });
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> Schedule(int id, ScheduleForm form)
    {
        if (await Save(async () => await Market.SaveSchedule(Viewer, id, form, await Marketplace.ValidateUpload(form.Image, HttpContext.RequestAborted))))
        {
            TempData["Success"] = id == 0 ? "Schedule published." : "Schedule updated.";
            return RedirectToAction(nameof(Schedules));
        }
        await SetSchedule(id > 0 ? (await Market.OwnSchedule(Viewer, id)).Item : null);
        return View(form);
    }

    private async Task SetSchedule(Tiangge.Data.Row? item)
    {
        var areas = (await Market.Reference()).Areas;
        if (item is not null && areas.All(a => a.Id != item.Int("area_id")))
        {
            areas = [..areas, new Tiangge.Data.Row(new Dictionary<string, string>
            {
                ["id"] = item["area_id"], ["name"] = item["area"]
            })];
        }
        ViewData["Areas"] = areas;
        ViewData["Products"] = await Market.ScheduleProductOptions(Viewer);
        ViewData["Item"] = item;
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> CancelSchedule(int id) =>
        await BackWithResult(() => Market.CancelSchedule(Viewer, id), "Schedule cancelled.", nameof(Schedules));

    [Authorize(Roles = "seller"), HttpGet]
    public async Task<IActionResult> Store()
    {
        ViewData["Categories"] = (await Market.Reference()).Categories;
        ViewData["Dashboard"] = await Market.Dashboard(Viewer, storeOnly: true);
        return View(await Market.Store(Viewer));
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> Store(StoreForm form)
    {
        if (await Save(async () => await Market.UpdateStore(Viewer, form, await Marketplace.ValidateUpload(form.Avatar, HttpContext.RequestAborted), await Marketplace.ValidateUpload(form.Cover, HttpContext.RequestAborted))))
        {
            TempData["Success"] = "Shop profile saved.";
            return RedirectToAction(nameof(Store));
        }
        ViewData["Categories"] = (await Market.Reference()).Categories;
        ViewData["Dashboard"] = await Market.Dashboard(Viewer, storeOnly: true);
        return View(form);
    }

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> Qr(IFormFile? image, bool remove) => await BackWithResult(async () =>
    {
        var upload = remove ? null : await Marketplace.ValidateUpload(image, HttpContext.RequestAborted) ?? throw new RuleException("Choose a QR image to upload.");
        await Market.SaveQr(Viewer, upload);
    }, remove ? "Payment QR removed." : "Payment QR saved.", nameof(Store));

    [Authorize(Roles = "seller"), HttpGet]
    public IActionResult Confirm() => View();

    [Authorize(Roles = "seller"), HttpPost]
    public async Task<IActionResult> Confirm(string? email, bool complete)
    {
        if (!complete || string.IsNullOrWhiteSpace(email) || email.Length > 100 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            ModelState.AddModelError("", "Enter the buyer's email and confirm the purchase took place.");
        if (!await Save(() => Market.ConfirmPurchase(Viewer, email!)))
            return View();
        TempData["Success"] = "Purchase confirmed. The buyer can now leave a review.";
        return RedirectToAction(nameof(Index));
    }
}
