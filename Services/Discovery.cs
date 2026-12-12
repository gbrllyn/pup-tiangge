using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    private const string ScheduleDetails = """
        SELECT sc.*,s.business_name,a.name AS area,
          coalesce((SELECT string_agg(p.name, ', ' ORDER BY p.name) FROM schedule_products sp
                    JOIN public_products p ON p.id=sp.product_id WHERE sp.schedule_id=sc.id), '') AS offered
        FROM public_schedules sc JOIN public_seller_profiles s ON s.id=sc.seller_id
        JOIN selling_areas a ON a.id=sc.area_id
        """;

    private const string ProductDetails = """
        SELECT p.*,s.business_name,c.name AS category,c.icon,
          coalesce(nullif(p.image_url,''), (SELECT i.upload_id::text FROM product_images i WHERE i.product_id=p.id ORDER BY i.id LIMIT 1)) AS display_image
        FROM public_products p JOIN public_seller_profiles s ON s.id=p.seller_id
        JOIN categories c ON c.id=p.category_id
        """;

    public SearchPage Browse(BrowseFilter f) => Run(0, "guest", db =>
    {
        var keyword = Clean(f.Q);
        var limit = f.Home ? 6 : 18;
        var offset = (f.Page - 1) * limit;
        var products = f.Tab is "sellers" or "schedules" ? [] : db.Query(ProductDetails + """
        
        WHERE ($1::text IS NULL OR p.name ILIKE $1 OR s.business_name ILIKE $1 OR p.description ILIKE $1)
          AND ($2::int IS NULL OR p.category_id=$2)
          AND ($3::numeric IS NULL OR p.price >= $3) AND ($4::numeric IS NULL OR p.price <= $4)
          AND ($5::text IS NULL OR p.availability::text=$5)
          AND (($6::int IS NULL AND $7::date IS NULL AND $8::time IS NULL) OR EXISTS (
            SELECT 1 FROM public_schedules sc WHERE sc.seller_id=s.id AND sc.sell_date>=CURRENT_DATE
              AND sc.status IN ('scheduled','available','temporarily_unavailable')
              AND ($6 IS NULL OR sc.area_id=$6) AND ($7 IS NULL OR sc.sell_date=$7)
              AND ($8 IS NULL OR ($8>=sc.start_time AND $8<sc.end_time))
              AND (NOT EXISTS(SELECT 1 FROM schedule_products sp WHERE sp.schedule_id=sc.id)
                OR EXISTS(SELECT 1 FROM schedule_products sp WHERE sp.schedule_id=sc.id AND sp.product_id=p.id))))
        ORDER BY p.created_at DESC,p.id DESC LIMIT $9 OFFSET $10
        """, Pattern(keyword), f.Category, f.Min, f.Max, Clean(f.Availability), f.Area, f.Date, f.Time,
            f.Home ? limit : limit + 1, offset);
        var sellers = f.Tab is "products" or "schedules" ? [] : db.Query("""
        SELECT s.*,c.name AS category,c.icon,r.average_rating,r.review_count
        FROM public_seller_profiles s LEFT JOIN categories c ON c.id=s.primary_category_id
        JOIN seller_rating_summary r ON r.seller_id=s.id
        WHERE (($1::text IS NULL AND $2::int IS NULL AND $3::numeric IS NULL AND $4::numeric IS NULL AND $5::text IS NULL)
          OR (($1 IS NULL OR s.business_name ILIKE $1) AND ($2 IS NULL OR s.primary_category_id=$2)
            AND $3 IS NULL AND $4 IS NULL AND $5 IS NULL)
          OR EXISTS(SELECT 1 FROM public_products p WHERE p.seller_id=s.id
            AND ($1 IS NULL OR s.business_name ILIKE $1 OR p.name ILIKE $1 OR p.description ILIKE $1)
            AND ($2 IS NULL OR p.category_id=$2) AND ($3 IS NULL OR p.price >= $3)
            AND ($4 IS NULL OR p.price <= $4) AND ($5 IS NULL OR p.availability::text=$5)))
          AND (($6::int IS NULL AND $7::date IS NULL AND $8::time IS NULL) OR EXISTS (
            SELECT 1 FROM public_schedules sc WHERE sc.seller_id=s.id AND sc.sell_date>=CURRENT_DATE
              AND sc.status IN ('scheduled','available','temporarily_unavailable')
              AND ($6 IS NULL OR sc.area_id=$6) AND ($7 IS NULL OR sc.sell_date=$7)
              AND ($8 IS NULL OR ($8>=sc.start_time AND $8<sc.end_time))))
        ORDER BY s.business_name,s.id LIMIT $9 OFFSET $10
        """, Pattern(keyword), f.Category, f.Min, f.Max, Clean(f.Availability), f.Area, f.Date, f.Time,
            f.Home ? limit : limit + 1, offset);
        var schedules = f.Tab is "products" or "sellers" ? [] : db.Query(ScheduleDetails + """

        WHERE sc.sell_date >= CURRENT_DATE AND ($4::date IS NULL OR sc.sell_date=$4)
          AND (NOT $11::boolean OR (sc.sell_date=CURRENT_DATE AND lower(a.name)='lagoon'
            AND sc.status IN ('available','scheduled','temporarily_unavailable')))
          AND ($3::int IS NULL OR sc.area_id=$3)
          AND ($5::time IS NULL OR ($5>=sc.start_time AND $5<sc.end_time))
          AND (($1::text IS NULL AND $2::int IS NULL AND $6::numeric IS NULL AND $7::numeric IS NULL AND $8::text IS NULL)
           OR (($1 IS NULL OR s.business_name ILIKE $1) AND ($2 IS NULL OR s.primary_category_id=$2)
                AND $6 IS NULL AND $7 IS NULL AND $8 IS NULL)
           OR EXISTS (SELECT 1 FROM public_products p WHERE p.seller_id=s.id
                AND ($1 IS NULL OR s.business_name ILIKE $1 OR p.name ILIKE $1 OR p.description ILIKE $1)
                AND ($2 IS NULL OR p.category_id=$2) AND ($6 IS NULL OR p.price >= $6)
                AND ($7 IS NULL OR p.price <= $7) AND ($8 IS NULL OR p.availability::text=$8)
                AND (NOT EXISTS(SELECT 1 FROM schedule_products sp WHERE sp.schedule_id=sc.id)
                  OR EXISTS(SELECT 1 FROM schedule_products sp WHERE sp.schedule_id=sc.id AND sp.product_id=p.id))))
        ORDER BY sc.sell_date,sc.start_time,sc.id LIMIT $9 OFFSET $10
        """, Pattern(keyword), f.Category, f.Area, f.Date, f.Time, f.Min, f.Max, Clean(f.Availability),
            f.Home ? limit : limit + 1, offset, f.Home);
        return new SearchPage(f, Categories(db), Areas(db), products.Take(limit).ToList(),
            sellers.Take(limit).ToList(), schedules.Take(limit).ToList(),
            products.Count > limit || sellers.Count > limit || schedules.Count > limit);
    });

    private static string? Pattern(string? keyword) => keyword is null ? null :
        "%" + keyword.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public SellerPage? PublicSeller(int id, int viewer) => As(viewer, db =>
    {
        var seller = db.One("""
            SELECT s.*,c.name AS category,c.icon,r.average_rating,r.review_count
            FROM public_seller_profiles s LEFT JOIN categories c ON c.id=s.primary_category_id
            JOIN seller_rating_summary r ON r.seller_id=s.id WHERE s.id=$1
            """, id);
        if (seller is null)
            return null;
        var canFollow = viewer > 0 && !Exists(db, "SELECT id FROM seller_profiles WHERE id=$1 AND user_id=$2", id, viewer);
        return new SellerPage(seller,
            db.Query(ProductDetails + " WHERE p.seller_id=$1 ORDER BY p.created_at DESC,p.id DESC", id),
            db.Query(ScheduleDetails + " WHERE sc.seller_id=$1 AND sc.sell_date>=CURRENT_DATE ORDER BY sc.sell_date,sc.start_time,sc.id", id),
            db.Query("SELECT * FROM public_reviews WHERE seller_id=$1 ORDER BY created_at DESC,id DESC", id),
            db.Query("SELECT platform,url FROM public_social_links WHERE seller_id=$1 ORDER BY platform", id),
            db.Query("""
                SELECT t.id,t.confirmed_at FROM confirmed_transactions t
                WHERE t.buyer_id=$1 AND t.seller_id=$2
                 AND NOT EXISTS (SELECT 1 FROM reviews r WHERE r.transaction_id=t.id)
                ORDER BY t.confirmed_at DESC
                """, viewer, id),
            canFollow && Exists(db, "SELECT id FROM follows WHERE seller_id=$1 AND user_id=$2", id, viewer),
            canFollow,
            viewer > 0 && Exists(db, "SELECT id FROM qr_codes WHERE seller_id=$1 AND image_url !~ '^https?://'", id));
    });

    public Row? PublicProduct(int id) => Run(0, "guest", db => db.One(ProductDetails + " WHERE p.id=$1", id));

    public List<Row> PublicGallery(int product) => Run(0, "guest", db => db.Query("""
        SELECT i.id,i.upload_id FROM product_images i JOIN public_products p ON p.id=i.product_id
        WHERE p.id=$1 ORDER BY i.id
        """, product));

    public void Follow(int user, int seller, bool follow) => As(user, db =>
    {
        if (follow)
        {
            Need(Exists(db, "SELECT id FROM active_sellers WHERE id=$1 AND user_id<>$2", seller, user),
                "This seller cannot be followed.");
            db.Execute("INSERT INTO follows(user_id,seller_id) VALUES($1,$2) ON CONFLICT DO NOTHING", user, seller);
        }
        else
            db.Execute("DELETE FROM follows WHERE user_id=$1 AND seller_id=$2", user, seller);
        return true;
    });

    public void Review(int user, int seller, int transaction, ReviewForm form) => As(user, db =>
    {
        Need(Exists(db, "SELECT id FROM active_sellers WHERE id=$1 AND user_id<>$2", seller, user), "Seller is unavailable.");
        Need(Exists(db, """
            INSERT INTO reviews(transaction_id,rating,comment)
            SELECT id,$4,$5 FROM confirmed_transactions WHERE id=$1 AND buyer_id=$2 AND seller_id=$3
            ON CONFLICT(transaction_id) DO NOTHING RETURNING id
            """, transaction, user, seller, form.Rating, Clean(form.Comment)),
            "Each seller-confirmed purchase can be reviewed once by its buyer.");
        return true;
    });

    public void Report(int user, ReportForm form) => As(user, db =>
    {
        Need(ReportReasons.Contains(form.Category), "Choose a report reason.");
        Need(Exists(db, "SELECT id FROM public_seller_profiles WHERE id=$1", form.SellerId), "Seller is unavailable.");
        Need(form.ProductId is null || form.ReviewId is null, "Choose one item to report.");
        Need(form.ProductId is null || Exists(db, "SELECT id FROM public_products WHERE id=$1 AND seller_id=$2", form.ProductId, form.SellerId),
            "Product is unavailable.");
        Need(form.ReviewId is null || Exists(db, "SELECT id FROM public_reviews WHERE id=$1 AND seller_id=$2", form.ReviewId, form.SellerId),
            "Review is unavailable.");
        db.Execute("""
            INSERT INTO reports(reporter_id,seller_id,product_id,review_id,reason_category,reason)
            VALUES($1,$2,$3,$4,$5::report_reason,$6)
            """, user, form.SellerId, form.ProductId, form.ReviewId, form.Category, form.Reason.Trim());
        return true;
    });
}
