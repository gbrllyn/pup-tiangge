using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed class HomeController(Marketplace market) : AppController(market)
{
    [HttpGet]
    public IActionResult Welcome()
    {
        var query = Request.Query;
        if (query.ContainsKey("tab") || query.ContainsKey("q") || query.ContainsKey("category") ||
            query.ContainsKey("area") || query.ContainsKey("date") || query.ContainsKey("time") ||
            query.ContainsKey("min") || query.ContainsKey("max") || query.ContainsKey("availability") ||
            query.ContainsKey("page"))
            return LocalRedirect(Url.RouteUrl("marketplace") + Request.QueryString.Value);
        var (categories, areas) = Market.Reference();
        int? CategoryId(string name) => categories.Find(category =>
            string.Equals(category["name"], name, StringComparison.OrdinalIgnoreCase))?.Id;
        string Sellers(int? category = null) => Url.RouteUrl("marketplace", new { tab = "sellers", category })!;
        var lagoon = areas.Find(area => string.Equals(area["name"], "Lagoon", StringComparison.OrdinalIgnoreCase));
        var stalls = Url.RouteUrl("marketplace", new
        {
            tab = "schedules", area = lagoon?.Id, date = Marketplace.CampusToday().ToString("yyyy-MM-dd")
        })!;

        return View(new PatchCardModel[]
        {
            new(PatchShape.Oval, "Food", "Meryenda run, tara", "soup", Sellers(CategoryId("Food & Beverages"))),
            new(PatchShape.Hexagon, "Anik-aniks", "Pang-ayos ng bag mo", "bag", Sellers(CategoryId("Arts & Crafts"))),
            new(PatchShape.Circle, "Jewelry", "Bagay sa’yo ’to", "gem", Sellers(CategoryId("Jewelry & Accessories"))),
            new(PatchShape.Cloud, "Stalls", "Lakad-lakad sa Lagoon", "rainbow", stalls),
            new(PatchShape.Pill, "See all sellers", "Tingnan lahat ng sellers", "next", Sellers())
        });
    }

    public IActionResult Index(BrowseFilter filter)
    {
        if (filter.Min > filter.Max)
            ModelState.AddModelError("", "The maximum price must be at least the minimum price.");
        if (filter.Tab is not (null or "products" or "sellers" or "schedules"))
            return BadRequest();
        if (!ModelState.IsValid)
        {
            filter = new BrowseFilter { Tab = filter.Tab ?? "products" };
            ViewData["FilterError"] = "Check the search filters. The maximum price must be at least the minimum price.";
        }
        if (!filter.Home)
            filter.Tab ??= "products";
        return View(Market.Browse(filter));
    }

    public IActionResult Categories(string? q)
    {
        ViewData["Query"] = q;
        return View(Market.Reference().Categories.Where(c =>
            string.IsNullOrWhiteSpace(q) || c["name"].Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public IActionResult Seller(int id) => Market.PublicSeller(id, Viewer) is { } seller ? View(seller) : NotFound();
    public IActionResult Product(int id)
    {
        var product = Market.PublicProduct(id);
        if (product is null)
            return NotFound();
        ViewData["Seller"] = Market.PublicSeller(product.Int("seller_id"), Viewer);
        ViewData["Gallery"] = Market.PublicGallery(id);
        return View(product);
    }

    [Authorize]
    public IActionResult Qr(int id)
    {
        var seller = Market.PublicSeller(id, Viewer);
        return seller is { HasQr: true } ? View(seller.Seller) : NotFound();
    }

    [Authorize, HttpPost]
    public IActionResult Follow(int id, bool follow) =>
        BackWithResult(() => Market.Follow(Viewer, id, follow), follow ? "Seller followed." : "Seller unfollowed.", nameof(Seller), new { id });

    [Authorize]
    public IActionResult Review(int id, int transaction)
    {
        var seller = Market.PublicSeller(id, Viewer);
        if (seller?.Transactions.FirstOrDefault(x => x.Id == transaction) is not { } purchase)
            return NotFound();
        ViewData["Seller"] = seller.Seller;
        ViewData["Purchase"] = purchase;
        return View(new ReviewForm());
    }

    [Authorize, HttpPost]
    public IActionResult Review(int id, int transaction, ReviewForm form)
    {
        if (Save(() => Market.Review(Viewer, id, transaction, form)))
        {
            TempData["Success"] = "Review posted.";
            return RedirectToAction(nameof(Seller), new { id });
        }
        var seller = Market.PublicSeller(id, Viewer);
        if (seller is null)
            return NotFound();
        ViewData["Seller"] = seller.Seller;
        ViewData["Purchase"] = seller.Transactions.FirstOrDefault(x => x.Id == transaction);
        return View(form);
    }

    [Authorize]
    public IActionResult Report(int id, int? productId, int? reviewId)
    {
        var seller = Market.PublicSeller(id, Viewer);
        if (seller is null || (productId.HasValue && !seller.Products.Any(x => x.Id == productId)) ||
            (reviewId.HasValue && !seller.Reviews.Any(x => x.Id == reviewId)))
            return NotFound();
        ViewData["Seller"] = seller.Seller;
        return View(new ReportForm { SellerId = id, ProductId = productId, ReviewId = reviewId });
    }

    [Authorize, HttpPost]
    public IActionResult Report(ReportForm form)
    {
        if (Save(() => Market.Report(Viewer, form)))
        {
            TempData["Success"] = "Report submitted for review.";
            return RedirectToAction(nameof(Seller), new { id = form.SellerId });
        }
        ViewData["Seller"] = Market.PublicSeller(form.SellerId, Viewer)?.Seller;
        return View(form);
    }

    public IActionResult Terms() => View();

    [Route("Home/Error")]
    public IActionResult Error()
    {
        Response.StatusCode = 500;
        return View();
    }
}
