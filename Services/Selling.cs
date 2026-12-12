using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    private const string Applications = """
        SELECT a.*,p.id AS permit_id,p.permit_number,p.file_url,p.valid_from,p.valid_until
        FROM seller_applications a LEFT JOIN LATERAL (
          SELECT * FROM permits p WHERE p.application_id=a.id ORDER BY p.uploaded_at DESC,p.id DESC LIMIT 1
        ) p ON true
        """;

    public SellerDashboard Dashboard(int user) => As(user, db =>
    {
        var store = db.One("SELECT * FROM seller_profiles WHERE user_id=$1", user);
        var applications = db.Query(Applications + " WHERE a.user_id=$1 ORDER BY a.submitted_at DESC,a.id DESC", user);
        if (store is null)
            return new SellerDashboard(null, applications, [], [], false, false);
        return new SellerDashboard(store, applications,
            db.Query("""
                SELECT p.*,c.name AS category,c.icon FROM products p JOIN categories c ON c.id=p.category_id
                WHERE p.seller_id=$1 ORDER BY p.created_at DESC,p.id DESC
                """, store.Id),
            db.Query("""
                SELECT s.*,a.name AS area FROM schedules s JOIN selling_areas a ON a.id=s.area_id
                WHERE s.seller_id=$1 ORDER BY s.sell_date DESC,s.start_time DESC,s.id DESC
                """, store.Id),
            Exists(db, "SELECT id FROM active_sellers WHERE id=$1", store.Id),
            Exists(db, "SELECT id FROM qr_codes WHERE seller_id=$1", store.Id));
    });

    public StoreForm Store(int user) => As(user, db =>
    {
        var row = db.One("SELECT * FROM seller_profiles WHERE user_id=$1", user);
        var socials = row is null ? [] : db.Query(
            "SELECT platform,url FROM social_links WHERE seller_id=$1 ORDER BY id", row.Id);
        return new StoreForm
        {
            BusinessName = row?["business_name"] ?? "",
            CategoryId = int.TryParse(row?["primary_category_id"], out var id) ? id : 0,
            Description = row?["description"],
            Contact = row?["contact_info"],
            Facebook = socials.FirstOrDefault(x => x["platform"] == "facebook")?["url"],
            Instagram = socials.FirstOrDefault(x => x["platform"] == "instagram")?["url"],
            TikTok = socials.FirstOrDefault(x => x["platform"] == "tiktok")?["url"]
        };
    });

    public void Apply(int user, ApplicationForm form, Upload? permit, Upload? avatar, Upload? cover)
        => As(user, db =>
    {
        var account = Required(db.One("SELECT id,role FROM users WHERE id=$1 AND status='active' FOR UPDATE", user),
            "An active account is required.");
        Need(account["role"] != "admin", "Administrators cannot apply as sellers.");
        var renewal = account["role"] == "seller";
        var existing = db.One(Applications + """
             WHERE a.user_id=$1 AND a.status IN ('draft','pending','needs_correction') LIMIT 1
            """, user);
        Need(existing?["status"] != "pending", "Your application is already under review.");
        Need(!form.Draft || existing?["status"] != "needs_correction", "Submit the requested corrections for review.");
        var from = form.ValidFrom ?? ParseDate(existing?["valid_from"]);
        var until = form.ValidUntil ?? ParseDate(existing?["valid_until"]);
        if (!form.Draft)
        {
            Need(permit is not null || Guid.TryParse(existing?["file_url"], out _), "Upload your campus selling permit.");
            Need(from.HasValue && until.HasValue && until > from && until >= CampusToday(),
                "Enter a permit validity period with an end date after the start date and on or after today.");
        }
        if (permit is not null || form.ValidFrom.HasValue || form.ValidUntil.HasValue)
            Need(from.HasValue && until.HasValue && until > from, "Enter both permit dates in chronological order.");
        if (!renewal)
            SaveStore(db, user, form, avatar, cover);
        var status = form.Draft ? "draft" : "pending";
        var application = existing?.Id ?? db.One("""
            INSERT INTO seller_applications(user_id,type,status) VALUES($1,$2::application_type,$3::verification_status)
            RETURNING id
            """, user, renewal ? "renewal" : "new", status)!.Id;
        if (existing is not null)
            db.Execute("""
                UPDATE seller_applications SET status=$2::verification_status,submitted_at=now(),
                    admin_note=CASE WHEN $2='pending' THEN NULL ELSE admin_note END,
                    reviewed_by=NULL,reviewed_at=NULL WHERE id=$1
                """, application, status);
        if (permit is not null)
        {
            var upload = SaveUpload(db, user, "permit", permit);
            db.Execute("DELETE FROM permits WHERE application_id=$1", application);
            db.Execute("""
                INSERT INTO permits(application_id,permit_number,file_url,valid_from,valid_until) VALUES($1,$2,$3,$4,$5)
                """, application, Clean(form.PermitNumber), upload, from, until);
            RemoveUpload(db, existing?["file_url"]);
        }
        else if (!string.IsNullOrEmpty(existing?["permit_id"]) && from.HasValue && until.HasValue)
            db.Execute("""
                UPDATE permits SET permit_number=$2,valid_from=$3,valid_until=$4 WHERE id=$1
                """, existing.Int("permit_id"), Clean(form.PermitNumber), from, until);
        return true;
    });

    public void UpdateStore(int user, StoreForm form, Upload? avatar, Upload? cover) => As(user, db =>
    {
        Need(Exists(db, "SELECT id FROM users WHERE id=$1 AND role='seller' AND status='active' FOR UPDATE", user),
            "A seller account is required.");
        SaveStore(db, user, form, avatar, cover);
        return true;
    });

    private static void SaveStore(Session db, int user, StoreForm form, Upload? avatar, Upload? cover)
    {
        Need(Exists(db, "SELECT id FROM categories WHERE id=$1", form.CategoryId), "Choose an existing category.");
        var previous = db.One("SELECT id,avatar_url,cover_url FROM seller_profiles WHERE user_id=$1", user);
        var store = db.One("""
            INSERT INTO seller_profiles(user_id,primary_category_id,business_name,description,contact_info,avatar_url,cover_url)
            VALUES($1,$2,$3,$4,$5,$6,$7) ON CONFLICT(user_id) DO UPDATE
            SET primary_category_id=excluded.primary_category_id,business_name=excluded.business_name,
              description=excluded.description,contact_info=excluded.contact_info,
              avatar_url=coalesce(excluded.avatar_url,seller_profiles.avatar_url),
              cover_url=coalesce(excluded.cover_url,seller_profiles.cover_url)
            RETURNING id
            """, user, form.CategoryId, form.BusinessName.Trim(), Clean(form.Description), Clean(form.Contact),
            SaveUpload(db, user, "image", avatar), SaveUpload(db, user, "image", cover))!.Id;
        if (avatar is not null)
            RemoveUpload(db, previous?["avatar_url"]);
        if (cover is not null)
            RemoveUpload(db, previous?["cover_url"]);
        db.Execute("DELETE FROM social_links WHERE seller_id=$1 AND platform IN ('facebook','instagram','tiktok')", store);
        foreach (var (platform, url) in new[] { ("facebook", form.Facebook), ("instagram", form.Instagram), ("tiktok", form.TikTok) })
        {
            if (Clean(url) is not { } link)
                continue;
            Need(Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                (uri.Host == platform + ".com" || uri.Host.EndsWith("." + platform + ".com", StringComparison.Ordinal)) &&
                uri.UserInfo.Length == 0,
                $"Enter a valid HTTPS {Display.Label(platform)} profile link.");
            db.Execute("INSERT INTO social_links(seller_id,platform,url) VALUES($1,$2,$3)", store, platform, link);
        }
    }

    private static int VerifiedStore(Session db, int user)
    {
        Need(Exists(db, "SELECT id FROM users WHERE id=$1 AND role='seller' AND status='active' FOR UPDATE", user),
            "A seller account is required.");
        return Required(db.One("SELECT id,business_name FROM active_sellers WHERE user_id=$1", user),
            "An approved and currently valid permit is required.").Id;
    }

    public Row? OwnProduct(int user, int id) => As(user, db => db.One("""
        SELECT p.* FROM products p JOIN seller_profiles s ON s.id=p.seller_id WHERE s.user_id=$1 AND p.id=$2
        """, user, id));

    public List<Row> OwnGallery(int user, int product) => As(user, db => db.Query("""
        SELECT i.id,i.upload_id FROM product_images i
        JOIN products p ON p.id=i.product_id JOIN seller_profiles s ON s.id=p.seller_id
        WHERE p.id=$1 AND s.user_id=$2 ORDER BY i.id
        """, product, user));

    public void SaveProduct(int user, int id, ProductForm form, Upload? image, IReadOnlyList<Upload> gallery) => As(user, db =>
    {
        var seller = VerifiedStore(db, user);
        Need(Availability.Contains(form.Availability), "Choose a valid availability.");
        Need(form.Price == decimal.Round(form.Price, 2), "Enter a price with up to two decimal places.");
        Need(Exists(db, "SELECT id FROM categories WHERE id=$1", form.CategoryId), "Choose an existing category.");
        var update = id > 0;
        var previous = update ? Required(db.One("SELECT image_url FROM products WHERE id=$1 AND seller_id=$2 FOR UPDATE", id, seller),
            "This product is unavailable.")["image_url"] : null;
        var imageId = SaveUpload(db, user, "image", image) ?? (form.RemoveImage ? null : previous);
        object?[] values = [seller, form.CategoryId, form.Name.Trim(), form.Description.Trim(), form.Price, form.Availability, imageId];
        if (update)
            db.Execute("""
                UPDATE products SET category_id=$2,name=$3,description=$4,price=$5,
                    availability=$6::availability_status,image_url=$7 WHERE seller_id=$1 AND id=$8
                """, [..values, id]);
        else
        {
            id = db.One("""
                INSERT INTO products(seller_id,category_id,name,description,price,availability,image_url)
                VALUES($1,$2,$3,$4,$5,$6::availability_status,$7) RETURNING id
                """, values)!.Id;
            NotifyFollowers(db, seller, "new_listing", "New product from a seller you follow: " + form.Name.Trim(), false);
        }
        if (previous != imageId)
            RemoveUpload(db, previous);
        var current = db.Query("SELECT id,upload_id FROM product_images WHERE product_id=$1 ORDER BY id", id);
        var remove = current.Where(x => form.RemoveGalleryIds.Contains(x.Id)).ToList();
        Need(current.Count - remove.Count + gallery.Count <= 2, "A product can have up to two additional photos.");
        foreach (var photo in remove)
            RemoveUpload(db, photo["upload_id"]);
        foreach (var photo in gallery)
            db.Execute("INSERT INTO product_images(product_id,upload_id) VALUES($1,$2::uuid)", id, SaveUpload(db, user, "image", photo));
        return true;
    });

    public void RemoveProduct(int user, int id) => As(user, db =>
    {
        var product = Required(db.One("""
            SELECT p.image_url FROM products p JOIN seller_profiles s ON p.seller_id=s.id
            WHERE s.user_id=$1 AND p.id=$2 FOR UPDATE OF p
            """, user, id), "This product is unavailable.");
        var gallery = db.Query("SELECT upload_id FROM product_images WHERE product_id=$1", id);
        db.Execute("DELETE FROM products WHERE id=$1", id);
        RemoveUpload(db, product["image_url"]);
        foreach (var photo in gallery)
            RemoveUpload(db, photo["upload_id"]);
        return true;
    });

    public (Row? Item, int[] Products) OwnSchedule(int user, int id) => As(user, db =>
    {
        var item = db.One("""
            SELECT sc.* FROM schedules sc JOIN seller_profiles s ON s.id=sc.seller_id WHERE s.user_id=$1 AND sc.id=$2
            """, user, id);
        return (item, item is null ? [] : db.Query(
            "SELECT product_id AS id FROM schedule_products WHERE schedule_id=$1", id).Select(x => x.Id).ToArray());
    });

    public void SaveSchedule(int user, int id, ScheduleForm form, Upload? image) => As(user, db =>
    {
        var seller = VerifiedStore(db, user);
        var update = id > 0;
        var previous = update ? Required(db.One("SELECT * FROM schedules WHERE id=$1 AND seller_id=$2 FOR UPDATE", id, seller),
            "This schedule is unavailable.") : null;
        Need(form.SellDate.HasValue && (form.SellDate >= CampusToday() ||
            (update && ParseDate(previous?["sell_date"]) == form.SellDate)),
            "Choose today or a future selling date.");
        Need(form.StartTime.HasValue && form.EndTime.HasValue && form.EndTime > form.StartTime, "End time must be after start time.");
        Need(ScheduleStatus.Contains(form.Status), "Choose a valid status.");
        Need(Exists(db, "SELECT id FROM selling_areas WHERE id=$1 AND (is_active OR id=$2)", form.AreaId,
            previous?.Int("area_id")), "Choose an active selling area.");
        var selected = form.ProductIds.Distinct().ToArray();
        Need(selected.Length <= 100, "Choose up to 100 products for a schedule.");
        foreach (var product in selected)
            Need(Exists(db, "SELECT id FROM products WHERE id=$1 AND seller_id=$2 AND NOT is_hidden FOR KEY SHARE", product, seller),
                "Only your visible products can be added.");
        var previousImage = previous?["promo_image_url"];
        var imageId = SaveUpload(db, user, "image", image) ?? (form.RemoveImage ? null : previousImage);
        object?[] data = [seller, form.AreaId, form.SellDate, form.StartTime, form.EndTime, form.Status,
            Clean(form.Stall), Clean(form.Location), Clean(form.Announcement), imageId];
        if (update)
        {
            db.Execute("""
                UPDATE schedules SET area_id=$2,sell_date=$3,start_time=$4,end_time=$5,status=$6::schedule_status,
                  stall_label=$7,location_note=$8,announcement_text=$9,promo_image_url=$10
                WHERE seller_id=$1 AND id=$11
                """, [..data, id]);
            db.Execute("DELETE FROM schedule_products WHERE schedule_id=$1", id);
            NotifyFollowers(db, seller, "schedule_changed",
                form.Status == "cancelled" ? "A seller you follow cancelled a selling schedule." : "A seller you follow updated a selling schedule.", true);
        }
        else
        {
            id = db.One("""
                INSERT INTO schedules(seller_id,area_id,sell_date,start_time,end_time,status,stall_label,
                    location_note,announcement_text,promo_image_url)
                VALUES($1,$2,$3,$4,$5,$6::schedule_status,$7,$8,$9,$10) RETURNING id
                """, data)!.Id;
            if (Clean(form.Announcement) is { } announcement)
                NotifyFollowers(db, seller, "announcement", "New booth announcement: " + announcement, false);
        }
        foreach (var product in selected)
            db.Execute("INSERT INTO schedule_products(schedule_id,product_id) VALUES($1,$2)", id, product);
        if (previousImage != imageId)
            RemoveUpload(db, previousImage);
        return true;
    });

    public void CancelSchedule(int user, int id) => As(user, db =>
    {
        var row = db.One("""
            UPDATE schedules sc SET status='cancelled' FROM seller_profiles s
            WHERE s.id=sc.seller_id AND s.user_id=$1 AND sc.id=$2 AND sc.status<>'cancelled' RETURNING sc.seller_id
            """, user, id);
        if (row is not null)
            NotifyFollowers(db, row.Int("seller_id"), "schedule_changed", "A seller you follow cancelled a selling schedule.", true);
        return true;
    });

    public void ConfirmPurchase(int user, string email) => As(user, db =>
    {
        var seller = VerifiedStore(db, user);
        var buyer = Required(db.One("SELECT id FROM users WHERE lower(email)=$1 AND id<>$2 AND status='active' AND role<>'admin'",
            Email(email), user), "Enter the email of an active buyer other than yourself.");
        db.Execute("INSERT INTO confirmed_transactions(seller_id,buyer_id) VALUES($1,$2)", seller, buyer.Id);
        Notify(db, buyer.Id, "purchase_confirmed", "A seller confirmed your purchase. Open the seller's profile to leave a review.");
        return true;
    });

    private static DateOnly? ParseDate(string? date) => DateOnly.TryParse(date, out var value) ? value : null;
    public static DateOnly CampusToday() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
}
