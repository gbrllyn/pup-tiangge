using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Models;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed partial class HomeController
{
    [HttpGet]
    public Task<IActionResult> Product(int id, bool showReviews, int reviewPage, CancellationToken cancellationToken) =>
        RenderProduct(id, showReviews, reviewPage, null, cancellationToken);

    [HttpGet]
    public async Task<IActionResult> ProductReviews(int id, int page, CancellationToken cancellationToken)
    {
        var reviews = await Market.ProductReviews(id, Viewer, new ListPage(page, 10), null, cancellationToken);
        return reviews is null ? NotFound() : PartialView("_ProductReviewFragments", reviews);
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> ProductLike(int id, bool? liked, CancellationToken cancellationToken)
    {
        if (liked is null || !ModelState.IsValid)
            return BadRequest(new { message = "Choose whether to like this product." });
        var wantsJson = Request.GetTypedHeaders().Accept?.Any(type => type.MediaType == "application/json") == true;
        try
        {
            var result = await Market.SetProductLike(id, Viewer, liked.Value, cancellationToken);
            return wantsJson ? Json(result) : RedirectToAction(nameof(Product), new { id });
        }
        catch (RuleException error)
        {
            return NotFound(new { message = error.Message });
        }
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> SaveProductReview(int id, ProductReviewForm form, CancellationToken cancellationToken)
    {
        var wantsJson = Request.GetTypedHeaders().Accept?.Any(type => type.MediaType == "application/json") == true;
        if (await Save(() => Market.SaveProductReview(id, Viewer, form, cancellationToken)))
        {
            if (wantsJson)
                return NoContent();
            TempData["Success"] = form.ReviewId.HasValue ? "Review updated." : "Review published.";
            return ToProductReviews(id);
        }
        if (wantsJson)
        {
            var message = ModelState.Values.SelectMany(entry => entry.Errors)
                .Select(error => error.ErrorMessage).FirstOrDefault(error => !string.IsNullOrWhiteSpace(error));
            return UnprocessableEntity(new { message = message ?? "Check your rating and try again." });
        }
        return await RenderProduct(id, true, 1, form, cancellationToken);
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> DeleteProductReview(int id, int reviewId, CancellationToken cancellationToken)
    {
        if (await Save(() => Market.DeleteProductReview(id, reviewId, Viewer, cancellationToken)))
        {
            TempData["Success"] = "Review deleted.";
            return ToProductReviews(id);
        }
        return await RenderProduct(id, true, 1, null, cancellationToken);
    }

    [Authorize(Roles = "admin"), HttpPost]
    public async Task<IActionResult> ModerateProductReview(int id, int reviewId, CancellationToken cancellationToken)
    {
        if (await Save(() => Market.ModerateProductReview(Viewer, id, reviewId)))
        {
            TempData["Success"] = "Review removed.";
            return ToProductReviews(id);
        }
        return await RenderProduct(id, true, 1, null, cancellationToken);
    }

    private IActionResult ToProductReviews(int id) =>
        RedirectToAction(nameof(Product), null, new { id, showReviews = true }, "reviews");

    private async Task<IActionResult> RenderProduct(int id, bool showReviews, int page, ProductReviewForm? draft,
        CancellationToken cancellationToken)
    {
        var detail = await Market.ProductPage(id, Viewer, cancellationToken);
        if (detail is null)
            return NotFound();
        if (showReviews)
        {
            var reviews = await Market.ProductReviews(id, Viewer, new ListPage(page, 10), draft, cancellationToken);
            if (reviews is null)
                return NotFound();
            // The form's hidden review ID comes from the current database row.
            ModelState.Remove(nameof(ProductReviewForm.ReviewId));
            detail = detail with { Reviews = reviews };
        }
        return View(nameof(Product), detail);
    }
}
