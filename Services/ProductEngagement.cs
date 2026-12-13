using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    private static int PublicProductOwner(Row? product) =>
        Required(product, "This product is unavailable.").Int("user_id");

    private static Task<Row?> FindPublicProductOwner(Session db, int product) => db.One("""
        SELECT s.user_id FROM public_products p JOIN seller_profiles s ON s.id=p.seller_id WHERE p.id=$1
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
                SELECT id,rating,comment FROM product_reviews WHERE product_id=$1 AND user_id=$2
                """, product, viewer) : null;
            var totals = (await db.One("""
                SELECT count(*) AS count, coalesce(round(avg(rating),1),0) AS average
                FROM product_reviews WHERE product_id=$1
                """, product))!;
            var rows = await db.Query("""
                SELECT r.id,r.product_id,r.user_id,r.rating,r.comment,
                       extract(epoch FROM r.created_at) AS created_epoch,
                       extract(epoch FROM r.updated_at) AS updated_epoch,
                       concat_ws(' ',u.first_name,u.last_name) AS reviewer
                FROM product_reviews r JOIN users u ON u.id=r.user_id
                WHERE r.product_id=$1
                ORDER BY r.created_at DESC,r.id DESC LIMIT $2 OFFSET $3
                """, product, paging.Limit, paging.Offset);
            var items = rows.Take(paging.Size).Select(row => new ProductReview(row.Id, row.Int("product_id"),
                row.Int("user_id"), row.Int("rating"), row["comment"],
                DateTimeOffset.UnixEpoch.AddSeconds((double)row.Money("created_epoch")),
                DateTimeOffset.UnixEpoch.AddSeconds((double)row.Money("updated_epoch")), row["reviewer"])).ToList();
            draft ??= own is null ? new ProductReviewForm() :
                new ProductReviewForm { ReviewId = own.Id, Rating = own.Int("rating"), Comment = own["comment"] };
            // An out-of-date create form can become an edit form after a concurrent submission.
            draft.ReviewId = own?.Id;
            return new ProductReviews(product, totals.Money("average"), totals.Int("count"),
                paging.WithMore(rows.Count), items, draft, canReview, own is not null);
        }, cancellationToken);

    public Task SaveProductReview(int product, int viewer, ProductReviewForm form, CancellationToken cancellationToken) =>
        Run(viewer, "member", async db =>
        {
            Need(PublicProductOwner(await FindPublicProductOwner(db, product)) != viewer,
                "You can review other sellers' products.");
            var comment = Clean(form.Comment);
            Need(form.Rating is >= 1 and <= 5 && (comment?.Length ?? 0) <= 1000,
                "Choose a rating from 1 to 5 stars and keep your review to 1,000 characters or fewer.");
            if (form.ReviewId is int review)
                Need(await Exists(db, """
                    UPDATE product_reviews SET rating=$4,comment=$5,updated_at=now()
                    WHERE id=$1 AND product_id=$2 AND user_id=$3 RETURNING id
                    """, review, product, viewer, form.Rating, comment),
                    "That review changed. Check the current form and try again.");
            else
                Need(await Exists(db, """
                    INSERT INTO product_reviews(product_id,user_id,rating,comment) VALUES($1,$2,$3,$4)
                    ON CONFLICT(product_id,user_id) DO NOTHING RETURNING id
                    """, product, viewer, form.Rating, comment), "You already reviewed this product. You can edit your review below.");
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
