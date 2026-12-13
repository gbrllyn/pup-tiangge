using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    private static int PublicProductOwner(Row? product) =>
        Required(product, "This product is unavailable.").Int("user_id");

    private static Task<Row?> FindPublicProductOwner(Session db, int product) => db.One("""
        SELECT s.user_id,p.name FROM public_products p JOIN seller_profiles s ON s.id=p.seller_id WHERE p.id=$1
        """, product);

    private static async Task<ProductLikeState> ReadProductLikes(Session db, int product, int viewer)
    {
        var totals = (await db.One("""
            SELECT count(*) AS count,coalesce(bool_or(user_id=$2),false) AS liked
            FROM product_likes WHERE product_id=$1
            """, product, viewer))!;
        return new ProductLikeState(totals.Int("count"), totals.True("liked"));
    }

    public Task<ProductLikeState> SetProductLike(int product, int viewer, bool liked, CancellationToken cancellationToken) =>
        Run(viewer, "member", async db =>
        {
            _ = PublicProductOwner(await FindPublicProductOwner(db, product));
            if (liked)
                await db.Execute("""
                    INSERT INTO product_likes(product_id,user_id) VALUES($1,$2)
                    ON CONFLICT(product_id,user_id) DO NOTHING
                    """, product, viewer);
            else
                await db.Execute("DELETE FROM product_likes WHERE product_id=$1 AND user_id=$2", product, viewer);

            return await ReadProductLikes(db, product, viewer);
        }, cancellationToken);

    public Task<ProductReviews?> ProductReviews(int product, int viewer, ListPage paging,
        ProductReviewForm? draft, CancellationToken cancellationToken) =>
        Run<ProductReviews?>(viewer, "member", async db =>
        {
            var owner = await FindPublicProductOwner(db, product);
            if (owner is null)
                return null;

            var canReview = viewer > 0 && owner.Int("user_id") != viewer;
            var own = canReview ? await db.One("""
                SELECT id,rating,comment,is_anonymous FROM product_reviews WHERE product_id=$1 AND user_id=$2
                """, product, viewer) : null;
            var ratings = await db.Query("""
                SELECT rating,count(*) AS count FROM product_reviews WHERE product_id=$1 GROUP BY rating
                """, product);
            var counts = ratings.ToDictionary(row => row.Int("rating"), row => row.Int("count"));
            var bands = Enumerable.Range(1, 5).Reverse().Select(rating => new RatingBand(rating, counts.GetValueOrDefault(rating))).ToList();
            var total = bands.Sum(band => band.Count);
            var average = total == 0 ? 0 : Math.Round(bands.Sum(band => (decimal)band.Rating * band.Count) / total, 1, MidpointRounding.AwayFromZero);
            var rows = await ReadReviewPage(db, product, viewer, paging.Limit, paging.Offset);
            var items = rows.Take(paging.Size).ToList();
            var highlights = paging.Page == 1 ? items : await ReadReviewPage(db, product, viewer, 10, 0);
            draft ??= own is null ? new ProductReviewForm() :
                new ProductReviewForm
                {
                    ReviewId = own.Id, Rating = own.Int("rating"), Comment = own["comment"],
                    IsAnonymous = own.True("is_anonymous")
                };
            // An out-of-date create form can become an edit form after a concurrent submission.
            draft.ReviewId = own?.Id;
            return new ProductReviews(product, owner["name"], average, total, bands,
                paging.WithMore(rows.Count), items, highlights, draft, canReview);
        }, cancellationToken);

    private static async Task<List<ProductReview>> ReadReviewPage(Session db, int product, int viewer, int limit, int offset)
    {
        var rows = await db.Query("""
            SELECT r.id,r.rating,r.comment,r.is_anonymous,r.user_id=$2 AS is_viewer,
                   extract(epoch FROM r.created_at) AS created_epoch,
                   CASE WHEN r.is_anonymous THEN 'Anonymous' ELSE concat_ws(' ',u.first_name,u.last_name) END AS reviewer
            FROM product_reviews r JOIN users u ON u.id=r.user_id
            WHERE r.product_id=$1
            ORDER BY r.created_at DESC,r.id DESC LIMIT $3 OFFSET $4
            """, product, viewer, limit, offset);
        return rows.Select(row => new ProductReview(row.Id, row.Int("rating"), row["comment"],
            DateTimeOffset.UnixEpoch.AddSeconds((double)row.Money("created_epoch")),
            row["reviewer"], row.True("is_anonymous"), row.True("is_viewer"))).ToList();
    }

    public Task SaveProductReview(int product, int viewer, ProductReviewForm form, CancellationToken cancellationToken) =>
        Run(viewer, "member", async db =>
        {
            Need(PublicProductOwner(await FindPublicProductOwner(db, product)) != viewer,
                "You can review other sellers' products.");
            var comment = Clean(form.Comment);
            Need(form.Rating is >= 1 and <= 5 && (comment?.Length ?? 0) <= ProductReviewForm.CommentLimit,
                "Choose a rating from 1 to 5 stars and keep your review to 200 characters or fewer.");
            if (form.ReviewId is int review)
                Need(await Exists(db, """
                    UPDATE product_reviews SET rating=$4,comment=$5,is_anonymous=$6,updated_at=now()
                    WHERE id=$1 AND product_id=$2 AND user_id=$3 RETURNING id
                    """, review, product, viewer, form.Rating, comment, form.IsAnonymous),
                    "That review changed. Check the current form and try again.");
            else
                Need(await Exists(db, """
                    INSERT INTO product_reviews(product_id,user_id,rating,comment,is_anonymous) VALUES($1,$2,$3,$4,$5)
                    ON CONFLICT(product_id,user_id) DO NOTHING RETURNING id
                    """, product, viewer, form.Rating, comment, form.IsAnonymous), "You already reviewed this product. You can edit your review below.");
            return true;
        }, cancellationToken);

    public Task DeleteProductReview(int product, int review, int viewer, CancellationToken cancellationToken) =>
        Run(viewer, "member", async db =>
        {
            Need(await Exists(db, """
                DELETE FROM product_reviews WHERE id=$1 AND product_id=$2 AND user_id=$3 RETURNING id
                """, review, product, viewer), "Your review is no longer available.");
            return true;
        }, cancellationToken);

    public Task ModerateProductReview(int admin, int product, int review) => Admin(admin, async db =>
    {
        Need(await Exists(db, "DELETE FROM product_reviews WHERE id=$1 AND product_id=$2 RETURNING id",
            review, product), "That review is no longer available.");
        await Log(db, admin, "delete", "product_review", review);
        return true;
    });
}
