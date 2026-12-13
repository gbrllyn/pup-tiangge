using System.ComponentModel.DataAnnotations;
using Tiangge.Data;

namespace Tiangge.Models;

public sealed record ProductLike(int Id, int ProductId, int UserId, DateTimeOffset CreatedAt);

public sealed record ProductReview(int Id, int Rating, string? Comment, DateTimeOffset CreatedAt,
    string Reviewer, bool IsAnonymous, bool IsViewer)
{
    public string Initial => IsAnonymous ? "?" :
        string.Concat(Reviewer.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2)
            .Select(word => System.Globalization.StringInfo.GetNextTextElement(word))).ToUpperInvariant();
}

public sealed record ProductLikeState(int Count, bool Liked);

public sealed class ProductReviewForm
{
    public const int CommentLimit = 200;
    public int? ReviewId { get; set; }
    [Required(ErrorMessage = "Choose a star rating."), Range(1, 5, ErrorMessage = "Choose a rating from 1 to 5 stars.")]
    public int? Rating { get; set; }
    [StringLength(CommentLimit, ErrorMessage = "Keep your review to 200 characters or fewer.")]
    public string? Comment { get; set; }
    public bool IsAnonymous { get; set; }
}

public sealed record RatingBand(int Rating, int Count);

public sealed record ProductReviews(int ProductId, string ProductName, decimal Average, int Count,
    List<RatingBand> Distribution, ListPage Paging, List<ProductReview> Items, List<ProductReview> Highlights,
    ProductReviewForm Draft, bool CanReview)
{
    public bool HasReview => Draft.ReviewId.HasValue;
    public string CountLabel => $"{Count:N0} {(Count == 1 ? "review" : "reviews")}";
}

public sealed record ProductDetail(Row Product, List<Row> Gallery, ProductLikeState Likes, ProductReviews? Reviews);
