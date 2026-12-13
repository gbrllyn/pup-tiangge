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
    public IActionResult Index() => View(Market.Dashboard(Viewer));

    [Authorize(Roles = Member), HttpGet]
    public IActionResult Apply(int? categoryId)
    {
        var dashboard = Market.Dashboard(Viewer);
        var application = dashboard.Applications.FirstOrDefault(a => a["status"] is "draft" or "pending" or "needs_correction");
        if (application?["status"] == "pending")
            return RedirectToAction(nameof(Index));
        var store = Market.Store(Viewer);
        SetApplication(application);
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
    public IActionResult Apply(ApplicationForm form)
    {
        var renewal = User.IsInRole("seller");
        if (renewal)
            foreach (var field in new[] { "BusinessName", "CategoryId", "Description", "Contact", "Facebook", "Instagram", "TikTok" })
                ModelState.Remove(field);
        if (Save(() => Market.Apply(Viewer, form, Marketplace.ValidateUpload(form.Permit, true),
                renewal ? null : Marketplace.ValidateUpload(form.Avatar), renewal ? null : Marketplace.ValidateUpload(form.Cover))))
        {
            TempData["Success"] = form.Draft ? "Application draft saved." : "Application submitted.";
            return RedirectToAction(nameof(Index));
        }
        SetApplication(Market.Dashboard(Viewer).Applications.FirstOrDefault(a => a["status"] is "draft" or "pending" or "needs_correction"));
        return View(form);
    }

    private void SetApplication(Tiangge.Data.Row? application)
    {
        ViewData["Categories"] = Market.Reference().Categories;
        ViewData["Renewal"] = User.IsInRole("seller");
        ViewData["Existing"] = application;
    }

    [Authorize(Roles = "seller")]
    public IActionResult Products() => View(Market.Dashboard(Viewer));

    [Authorize(Roles = "seller")]
    public IActionResult Schedules() => View(Market.Dashboard(Viewer));

    [Authorize(Roles = "seller"), HttpGet]
    public IActionResult Product(int id = 0)
    {
        var item = id > 0 ? Market.OwnProduct(Viewer, id) : null;
        if (id > 0 && item is null)
            return NotFound();
        ViewData["Categories"] = Market.Reference().Categories;
        ViewData["Item"] = item;
        ViewData["Gallery"] = Market.OwnGallery(Viewer, id);
        return View(item is null ? new ProductForm() : new ProductForm
        {
            CategoryId = item.Int("category_id"), Name = item["name"], Description = item["description"],
            Price = item.Money("price"), Availability = item["availability"]
        });
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult Product(int id, ProductForm form)
    {
        if (form.Gallery.Length > 2)
            ModelState.AddModelError(nameof(form.Gallery), "Choose up to two additional photos.");
        if (Save(() => Market.SaveProduct(Viewer, id, form, Marketplace.ValidateUpload(form.Image),
                form.Gallery.Select(file => Marketplace.ValidateUpload(file)!).ToArray())))
        {
            TempData["Success"] = id == 0 ? "Product published." : "Product updated.";
            return RedirectToAction(nameof(Products));
        }
        ViewData["Categories"] = Market.Reference().Categories;
        ViewData["Item"] = id > 0 ? Market.OwnProduct(Viewer, id) : null;
        ViewData["Gallery"] = Market.OwnGallery(Viewer, id);
        return View(form);
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult RemoveProduct(int id) =>
        BackWithResult(() => Market.RemoveProduct(Viewer, id), "Product removed.", nameof(Products));

    [Authorize(Roles = "seller"), HttpGet]
    public IActionResult Schedule(int id = 0)
    {
        var (item, products) = id > 0 ? Market.OwnSchedule(Viewer, id) : (null, []);
        if (id > 0 && item is null)
            return NotFound();
        SetSchedule(item);
        return View(item is null ? new ScheduleForm { SellDate = Marketplace.CampusToday() } : new ScheduleForm
        {
            AreaId = item.Int("area_id"), SellDate = DateOnly.Parse(item["sell_date"]),
            StartTime = TimeOnly.Parse(item["start_time"]), EndTime = TimeOnly.Parse(item["end_time"]),
            Status = item["status"], Stall = item["stall_label"], Location = item["location_note"],
            Announcement = item["announcement_text"], ProductIds = products
        });
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult Schedule(int id, ScheduleForm form)
    {
        if (Save(() => Market.SaveSchedule(Viewer, id, form, Marketplace.ValidateUpload(form.Image))))
        {
            TempData["Success"] = id == 0 ? "Schedule published." : "Schedule updated.";
            return RedirectToAction(nameof(Schedules));
        }
        SetSchedule(id > 0 ? Market.OwnSchedule(Viewer, id).Item : null);
        return View(form);
    }

    private void SetSchedule(Tiangge.Data.Row? item)
    {
        var areas = Market.Reference().Areas;
        var dashboard = Market.Dashboard(Viewer);
        if (item is not null && areas.All(a => a.Id != item.Int("area_id")))
        {
            var history = dashboard.Schedules.FirstOrDefault(sc => sc.Id == item.Id);
            if (history is not null)
                areas.Add(new Tiangge.Data.Row(new() { ["id"] = history["area_id"], ["name"] = history["area"] }));
        }
        ViewData["Areas"] = areas;
        ViewData["Products"] = dashboard.Products.Where(x => !x.True("is_hidden")).ToList();
        ViewData["Item"] = item;
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult CancelSchedule(int id) =>
        BackWithResult(() => Market.CancelSchedule(Viewer, id), "Schedule cancelled.", nameof(Schedules));

    [Authorize(Roles = "seller"), HttpGet]
    public IActionResult Store()
    {
        ViewData["Categories"] = Market.Reference().Categories;
        ViewData["Dashboard"] = Market.Dashboard(Viewer);
        return View(Market.Store(Viewer));
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult Store(StoreForm form)
    {
        if (Save(() => Market.UpdateStore(Viewer, form, Marketplace.ValidateUpload(form.Avatar), Marketplace.ValidateUpload(form.Cover))))
        {
            TempData["Success"] = "Shop profile saved.";
            return RedirectToAction(nameof(Store));
        }
        ViewData["Categories"] = Market.Reference().Categories;
        ViewData["Dashboard"] = Market.Dashboard(Viewer);
        return View(form);
    }

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult Qr(IFormFile? image, bool remove) => BackWithResult(() =>
    {
        var upload = remove ? null : Marketplace.ValidateUpload(image) ?? throw new RuleException("Choose a QR image to upload.");
        Market.SaveQr(Viewer, upload);
    }, remove ? "Payment QR removed." : "Payment QR saved.", nameof(Store));

    [Authorize(Roles = "seller"), HttpGet]
    public IActionResult Confirm() => View();

    [Authorize(Roles = "seller"), HttpPost]
    public IActionResult Confirm(string? email, bool complete)
    {
        if (!complete || string.IsNullOrWhiteSpace(email) || email.Length > 100 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            ModelState.AddModelError("", "Enter the buyer's email and confirm the purchase took place.");
        if (!Save(() => Market.ConfirmPurchase(Viewer, email!)))
            return View();
        TempData["Success"] = "Purchase confirmed. The buyer can now leave a review.";
        return RedirectToAction(nameof(Index));
    }
}
