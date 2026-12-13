using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed class HomeController(Marketplace market) : AppController(market)
{
    [HttpGet]
    public async Task<IActionResult> Welcome(CancellationToken cancellationToken)
    {
        var query = Request.Query;
        if (query.ContainsKey("tab") || query.ContainsKey("q") || query.ContainsKey("category") ||
            query.ContainsKey("area") || query.ContainsKey("date") || query.ContainsKey("time") ||
            query.ContainsKey("min") || query.ContainsKey("max") || query.ContainsKey("availability") ||
            query.ContainsKey("page"))
            return LocalRedirect(Url.RouteUrl("marketplace") + Request.QueryString.Value);
        var (categories, areas) = await Market.Reference(cancellationToken);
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
            new(PatchShape.Oval, "Food", Sellers(CategoryId("Food & Beverages"))),
            new(PatchShape.Hexagon, "Anik-aniks", Sellers(CategoryId("Arts & Crafts"))),
            new(PatchShape.Circle, "Jewelry", Sellers(CategoryId("Jewelry & Accessories"))),
            new(PatchShape.Cloud, "Stalls", stalls)
        });
    }

    public async Task<IActionResult> Index(BrowseFilter filter, bool full, CancellationToken cancellationToken)
    {
        if (!PrepareBrowseFilter(ref filter))
            return BadRequest();
        if (full)
            return View(await Market.Browse(filter, cancellationToken));

        var query = QueryString.Create(Request.Query.Where(value =>
            !value.Key.Equals("full", StringComparison.OrdinalIgnoreCase))).Value;
        ViewData["ResultsUrl"] = Url.Action(nameof(BrowseResults)) + query;
        ViewData["FullResultsUrl"] = Url.RouteUrl("marketplace") + (string.IsNullOrEmpty(query) ? "?" : query + "&") + "full=true";
        if (filter.Home)
            return View(new SearchPage(filter, [], [], [], [], [], false));

        var (categories, areas) = await Market.Reference(cancellationToken);
        return View(new SearchPage(filter, categories, areas, [], [], [], false));
    }

    [HttpGet]
    [OutputCache(PolicyName = "MarketplaceResults")]
    public async Task<IActionResult> BrowseResults(BrowseFilter filter, CancellationToken cancellationToken) =>
        PrepareBrowseFilter(ref filter)
            ? PartialView("_BrowseResults", await Market.Browse(filter, cancellationToken))
            : BadRequest();

    private bool PrepareBrowseFilter(ref BrowseFilter filter)
    {
        if (filter.Min > filter.Max)
            ModelState.AddModelError("", "The maximum price must be at least the minimum price.");
        if (filter.Tab is not (null or "products" or "sellers" or "schedules"))
            return false;
        if (!ModelState.IsValid)
        {
            filter = new BrowseFilter { Tab = filter.Tab ?? "products" };
            ViewData["FilterError"] = "Check the search filters. The maximum price must be at least the minimum price.";
        }
        if (!filter.Home)
            filter.Tab ??= "products";
        return true;
    }

    public async Task<IActionResult> Categories(string? q, CancellationToken cancellationToken)
    {
        ViewData["Query"] = q;
        return View((await Market.Reference(cancellationToken)).Categories.Where(c =>
            string.IsNullOrWhiteSpace(q) || c["name"].Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public async Task<IActionResult> Seller(int id, int productPage = 1, int schedulePage = 1,
        int reviewPage = 1, int purchasePage = 1, int pageSize = 18)
    {
        var products = new ListPage(productPage, pageSize);
        var schedules = new ListPage(schedulePage, pageSize);
        var reviews = new ListPage(reviewPage, pageSize);
        var purchases = new ListPage(purchasePage, pageSize);
        var seller = await Market.PublicSeller(id, Viewer, products, schedules, reviews, purchases);
        if (seller is null)
            return NotFound();

        ViewData["ProductPager"] = new SectionPager(products.WithMore(seller.Products.Count), nameof(productPage), "products");
        ViewData["SchedulePager"] = new SectionPager(schedules.WithMore(seller.Schedules.Count), nameof(schedulePage), "schedule");
        ViewData["ReviewPager"] = new SectionPager(reviews.WithMore(seller.Reviews.Count), nameof(reviewPage), "reviews");
        ViewData["PurchasePager"] = new SectionPager(purchases.WithMore(seller.Transactions.Count), nameof(purchasePage), "reviews");
        return View(seller with
        {
            Products = seller.Products.Take(products.Size).ToList(),
            Schedules = seller.Schedules.Take(schedules.Size).ToList(),
            Reviews = seller.Reviews.Take(reviews.Size).ToList(),
            Transactions = seller.Transactions.Take(purchases.Size).ToList()
        });
    }

    public async Task<IActionResult> Product(int id, CancellationToken cancellationToken)
    {
        var (product, gallery) = await Market.ProductPage(id, Viewer, cancellationToken);
        if (product is null)
            return NotFound();
        ViewData["Gallery"] = gallery;
        return View(product);
    }

    [Authorize]
    public async Task<IActionResult> Qr(int id)
    {
        var seller = await Market.SellerForAction(id, Viewer, qr: true);
        return seller is not null ? View(seller) : NotFound();
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Follow(int id, bool follow) =>
        await BackWithResult(() => Market.Follow(Viewer, id, follow), follow ? "Seller followed." : "Seller unfollowed.", nameof(Seller), new { id });

    [Authorize]
    public async Task<IActionResult> Review(int id, int transaction)
    {
        var seller = await Market.SellerForAction(id, Viewer, transaction);
        if (seller is null)
            return NotFound();
        ViewData["Seller"] = seller;
        ViewData["PurchaseDate"] = seller["confirmed_at"];
        return View(new ReviewForm());
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Review(int id, int transaction, ReviewForm form)
    {
        if (await Save(() => Market.Review(Viewer, id, transaction, form)))
        {
            TempData["Success"] = "Review posted.";
            return RedirectToAction(nameof(Seller), new { id });
        }
        var seller = await Market.SellerForAction(id, Viewer, transaction);
        if (seller is null)
            return NotFound();
        ViewData["Seller"] = seller;
        ViewData["PurchaseDate"] = seller["confirmed_at"];
        return View(form);
    }

    [Authorize]
    public async Task<IActionResult> Report(int id, int? productId, int? reviewId)
    {
        var seller = await Market.SellerForAction(id, Viewer, product: productId, review: reviewId);
        if (seller is null)
            return NotFound();
        ViewData["Seller"] = seller;
        return View(new ReportForm { SellerId = id, ProductId = productId, ReviewId = reviewId });
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Report(ReportForm form)
    {
        if (await Save(() => Market.Report(Viewer, form)))
        {
            TempData["Success"] = "Report submitted for review.";
            return RedirectToAction(nameof(Seller), new { id = form.SellerId });
        }
        ViewData["Seller"] = await Market.SellerForAction(form.SellerId, Viewer);
        return View(form);
    }

    public IActionResult Terms() => View();

    [Route("Home/Error")]
    public IActionResult Error()
    {
        var path = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>()?.Path;
        if (string.Equals(path, "/Home/BrowseResults", StringComparison.OrdinalIgnoreCase))
            return Problem(statusCode: StatusCodes.Status500InternalServerError);
        Response.StatusCode = StatusCodes.Status500InternalServerError;
        return View();
    }
}
