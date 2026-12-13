using System.ComponentModel.DataAnnotations;
using Tiangge.Data;

namespace Tiangge.Models;

public sealed record ProductLike(int Id, int ProductId, int UserId, DateTimeOffset CreatedAt);

public sealed record ProductReview(int Id, int ProductId, int UserId, int Rating, string? Comment,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Reviewer);

public sealed record ProductLikeState(int Count, bool Liked);

public sealed class ProductReviewForm
{
    public int? ReviewId { get; set; }
    [Required(ErrorMessage = "Choose a star rating."), Range(1, 5, ErrorMessage = "Choose a rating from 1 to 5 stars.")]
    public int? Rating { get; set; }
    [StringLength(1000, ErrorMessage = "Keep your review to 1,000 characters or fewer.")]
    public string? Comment { get; set; }
}

public sealed record ProductReviews(int ProductId, decimal Average, int Count, ListPage Paging,
    List<ProductReview> Items, ProductReviewForm Draft, bool CanReview, bool HasReview);

public sealed record ProductDetail(Row Product, List<Row> Gallery, ProductLikeState Likes, ProductReviews? Reviews);
