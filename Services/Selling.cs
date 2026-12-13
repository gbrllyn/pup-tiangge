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

    public Task<Row?> CurrentApplication(int user) => As(user, db => db.One(Applications + """
         WHERE a.user_id=$1 AND a.status IN ('draft','pending','needs_correction')
         ORDER BY a.submitted_at DESC,a.id DESC LIMIT 1
        """, user));

    public Task<SellerDashboard> Dashboard(int user, ListPage? history = null, string? inventory = null,
        ListPage? paging = null, bool storeOnly = false) => As(user, async db =>
    {
        var store = await db.One("""
            SELECT s.id,s.business_name,
                   EXISTS(SELECT 1 FROM active_sellers a WHERE a.id=s.id) AS verified,
                   EXISTS(SELECT 1 FROM qr_codes q WHERE q.seller_id=s.id) AS has_qr
            FROM seller_profiles s WHERE s.user_id=$1
            """, user);
        var applications = history is null ? [] : await db.Query(Applications + """
             WHERE a.user_id=$1 ORDER BY a.submitted_at DESC,a.id DESC LIMIT $2 OFFSET $3
            """, user, history.Limit, history.Offset);
        if (store is null)
            return new SellerDashboard(null, applications, [], [], false, false);

        var verified = store.True("verified");
        var hasQr = store.True("has_qr");
        if (storeOnly)
            return new SellerDashboard(store, applications, [], [], verified, hasQr);

        if (inventory == "products" && paging is not null)
        {
            var products = await db.Query("""
                SELECT p.id,p.name,p.price,p.availability,p.is_hidden,c.name AS category
                FROM products p JOIN categories c ON c.id=p.category_id
                WHERE p.seller_id=$1 ORDER BY p.created_at DESC,p.id DESC LIMIT $2 OFFSET $3
                """, store.Id, paging.Limit, paging.Offset);
            return new SellerDashboard(store, applications, products, [], verified, hasQr);
        }

        const string scheduleQuery = """
            SELECT s.id,s.sell_date,s.start_time,s.end_time,s.status,s.stall_label,s.updated_at,a.name AS area
            FROM schedules s JOIN selling_areas a ON a.id=s.area_id
            """;
        if (inventory == "schedules" && paging is not null)
        {
            var schedules = await db.Query(scheduleQuery + """
                 WHERE s.seller_id=$1 ORDER BY s.sell_date DESC,s.start_time DESC,s.id DESC LIMIT $2 OFFSET $3
                """, store.Id, paging.Limit, paging.Offset);
            return new SellerDashboard(store, applications, [], schedules, verified, hasQr);
        }

        var counts = (await db.One("""
            SELECT (SELECT count(*) FROM products WHERE seller_id=$1) AS products,
                   (SELECT count(*) FROM schedules WHERE seller_id=$1 AND sell_date>=CURRENT_DATE AND status<>'cancelled') AS schedules
            """, store.Id))!;
        var today = await db.Query(scheduleQuery + """
             WHERE s.seller_id=$1 AND s.sell_date=CURRENT_DATE
               AND s.status IN ('available','scheduled','temporarily_unavailable')
             ORDER BY s.start_time DESC,s.id DESC LIMIT 1
            """, store.Id);
        return new SellerDashboard(store, applications, [], today, verified, hasQr, counts.Int("products"), counts.Int("schedules"));
    });

    public Task<List<Row>> ScheduleProductOptions(int user) => As(user, async db =>
    {
        var products = new List<Row>();
        var last = 0;
        while (true)
        {
            const int batchSize = 500;
            var batch = await db.Query("""
                SELECT p.id,p.name FROM products p JOIN seller_profiles s ON s.id=p.seller_id
                WHERE s.user_id=$1 AND p.id>$2 AND NOT p.is_hidden ORDER BY p.id LIMIT $3
                """, user, last, batchSize);
            products.AddRange(batch);
            if (batch.Count < batchSize)
                return products;
            last = batch[^1].Id;
        }
    });

    public Task<StoreForm> Store(int user) => As(user, async db =>
    {
        var row = await db.One("SELECT * FROM seller_profiles WHERE user_id=$1", user);
        var socials = row is null ? [] : await db.Query(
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

    public Task Apply(int user, ApplicationForm form, Upload? permit, Upload? avatar, Upload? cover)
        => As(user, async db =>
    {
        var account = Required(await db.One("SELECT id,role FROM users WHERE id=$1 AND status='active' FOR UPDATE", user),
            "An active account is required.");
        Need(account["role"] != "admin", "Administrators cannot apply as sellers.");
        var renewal = account["role"] == "seller";
        var existing = await db.One(Applications + """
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
            await SaveStore(db, user, form, avatar, cover);
        var status = form.Draft ? "draft" : "pending";
        var application = existing?.Id ?? (await db.One("""
            INSERT INTO seller_applications(user_id,type,status) VALUES($1,$2::application_type,$3::verification_status)
            RETURNING id
            """, user, renewal ? "renewal" : "new", status))!.Id;
        if (existing is not null)
            await db.Execute("""
                UPDATE seller_applications SET status=$2::verification_status,submitted_at=now(),
                    admin_note=CASE WHEN $2='pending' THEN NULL ELSE admin_note END,
                    reviewed_by=NULL,reviewed_at=NULL WHERE id=$1
                """, application, status);
        if (permit is not null)
        {
            var upload = await SaveUpload(db, user, "permit", permit);
            await db.Execute("DELETE FROM permits WHERE application_id=$1", application);
            await db.Execute("""
                INSERT INTO permits(application_id,permit_number,file_url,valid_from,valid_until) VALUES($1,$2,$3,$4,$5)
                """, application, Clean(form.PermitNumber), upload, from, until);
            await RemoveUpload(db, existing?["file_url"]);
        }
        else if (!string.IsNullOrEmpty(existing?["permit_id"]) && from.HasValue && until.HasValue)
            await db.Execute("""
                UPDATE permits SET permit_number=$2,valid_from=$3,valid_until=$4 WHERE id=$1
                """, existing.Int("permit_id"), Clean(form.PermitNumber), from, until);
        return true;
    });

    public Task UpdateStore(int user, StoreForm form, Upload? avatar, Upload? cover) => As(user, async db =>
    {
        Need(await Exists(db, "SELECT id FROM users WHERE id=$1 AND role='seller' AND status='active' FOR UPDATE", user),
            "A seller account is required.");
        await SaveStore(db, user, form, avatar, cover);
        return true;
    });

    private static async Task SaveStore(Session db, int user, StoreForm form, Upload? avatar, Upload? cover)
    {
        Need(await Exists(db, "SELECT id FROM categories WHERE id=$1", form.CategoryId), "Choose an existing category.");
        var previous = await db.One("SELECT id,avatar_url,cover_url FROM seller_profiles WHERE user_id=$1", user);
        var store = (await db.One("""
            INSERT INTO seller_profiles(user_id,primary_category_id,business_name,description,contact_info,avatar_url,cover_url)
            VALUES($1,$2,$3,$4,$5,$6,$7) ON CONFLICT(user_id) DO UPDATE
            SET primary_category_id=excluded.primary_category_id,business_name=excluded.business_name,
              description=excluded.description,contact_info=excluded.contact_info,
              avatar_url=coalesce(excluded.avatar_url,seller_profiles.avatar_url),
              cover_url=coalesce(excluded.cover_url,seller_profiles.cover_url)
            RETURNING id
            """, user, form.CategoryId, form.BusinessName.Trim(), Clean(form.Description), Clean(form.Contact),
            await SaveUpload(db, user, "image", avatar), await SaveUpload(db, user, "image", cover)))!.Id;
        if (avatar is not null)
            await RemoveUpload(db, previous?["avatar_url"]);
        if (cover is not null)
            await RemoveUpload(db, previous?["cover_url"]);
        await db.Execute("DELETE FROM social_links WHERE seller_id=$1 AND platform IN ('facebook','instagram','tiktok')", store);
        foreach (var (platform, url) in new[] { ("facebook", form.Facebook), ("instagram", form.Instagram), ("tiktok", form.TikTok) })
        {
            if (Clean(url) is not { } link)
                continue;
            Need(Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                (uri.Host == platform + ".com" || uri.Host.EndsWith("." + platform + ".com", StringComparison.Ordinal)) &&
                uri.UserInfo.Length == 0,
                $"Enter a valid HTTPS {Display.Label(platform)} profile link.");
            await db.Execute("INSERT INTO social_links(seller_id,platform,url) VALUES($1,$2,$3)", store, platform, link);
        }
    }

    private static async Task<int> VerifiedStore(Session db, int user)
    {
        Need(await Exists(db, "SELECT id FROM users WHERE id=$1 AND role='seller' AND status='active' FOR UPDATE", user),
            "A seller account is required.");
        return Required(await db.One("SELECT id,business_name FROM active_sellers WHERE user_id=$1", user),
            "An approved and currently valid permit is required.").Id;
    }

    public Task<Row?> OwnProduct(int user, int id) => As(user, async db => await db.One("""
        SELECT p.* FROM products p JOIN seller_profiles s ON s.id=p.seller_id WHERE s.user_id=$1 AND p.id=$2
        """, user, id));

    public Task<List<Row>> OwnGallery(int user, int product) => As(user, async db => await db.Query("""
        SELECT i.id,i.upload_id FROM product_images i
        JOIN products p ON p.id=i.product_id JOIN seller_profiles s ON s.id=p.seller_id
        WHERE p.id=$1 AND s.user_id=$2 ORDER BY i.id
        """, product, user));

    public Task SaveProduct(int user, int id, ProductForm form, Upload? image, IReadOnlyList<Upload> gallery) => As(user, async db =>
    {
        var seller = await VerifiedStore(db, user);
        Need(Availability.Contains(form.Availability), "Choose a valid availability.");
        Need(form.Price == decimal.Round(form.Price, 2), "Enter a price with up to two decimal places.");
        Need(await Exists(db, "SELECT id FROM categories WHERE id=$1", form.CategoryId), "Choose an existing category.");
        var update = id > 0;
        var previous = update ? Required(await db.One("SELECT image_url FROM products WHERE id=$1 AND seller_id=$2 FOR UPDATE", id, seller),
            "This product is unavailable.")["image_url"] : null;
        var imageId = await SaveUpload(db, user, "image", image) ?? (form.RemoveImage ? null : previous);
        object?[] values = [seller, form.CategoryId, form.Name.Trim(), form.Description.Trim(), form.Price, form.Availability, imageId];
        if (update)
            await db.Execute("""
                UPDATE products SET category_id=$2,name=$3,description=$4,price=$5,
                    availability=$6::availability_status,image_url=$7 WHERE seller_id=$1 AND id=$8
                """, [..values, id]);
        else
        {
            id = (await db.One("""
                INSERT INTO products(seller_id,category_id,name,description,price,availability,image_url)
                VALUES($1,$2,$3,$4,$5,$6::availability_status,$7) RETURNING id
                """, values))!.Id;
            await NotifyFollowers(db, seller, "new_listing", "New product from a seller you follow: " + form.Name.Trim(), false);
        }
        if (previous != imageId)
            await RemoveUpload(db, previous);
        var current = await db.Query("SELECT id,upload_id FROM product_images WHERE product_id=$1 ORDER BY id", id);
        var remove = current.Where(x => form.RemoveGalleryIds.Contains(x.Id)).ToList();
        Need(current.Count - remove.Count + gallery.Count <= 2, "A product can have up to two additional photos.");
        if (remove.Count > 0)
            await db.Execute("DELETE FROM uploads WHERE id=ANY($1)", remove.Select(photo => Guid.Parse(photo["upload_id"])).ToArray());
        foreach (var photo in gallery)
            await db.Execute("INSERT INTO product_images(product_id,upload_id) VALUES($1,$2::uuid)", id, await SaveUpload(db, user, "image", photo));
        return true;
    });

    public Task RemoveProduct(int user, int id) => As(user, async db =>
    {
        var product = Required(await db.One("""
            SELECT p.image_url FROM products p JOIN seller_profiles s ON p.seller_id=s.id
            WHERE s.user_id=$1 AND p.id=$2 FOR UPDATE OF p
            """, user, id), "This product is unavailable.");
        var gallery = await db.Query("SELECT upload_id FROM product_images WHERE product_id=$1", id);
        await db.Execute("DELETE FROM products WHERE id=$1", id);
        var removed = gallery.Select(photo => Guid.Parse(photo["upload_id"])).ToList();
        if (Guid.TryParse(product["image_url"], out var image))
            removed.Add(image);
        if (removed.Count > 0)
            await db.Execute("DELETE FROM uploads WHERE id=ANY($1)", removed.ToArray());
        return true;
    });

    public Task<(Row? Item, int[] Products)> OwnSchedule(int user, int id) => As(user, async db =>
    {
        var item = await db.One("""
            SELECT sc.*,a.name AS area FROM schedules sc JOIN seller_profiles s ON s.id=sc.seller_id
            JOIN selling_areas a ON a.id=sc.area_id WHERE s.user_id=$1 AND sc.id=$2
            """, user, id);
        return (item, item is null ? [] : (await db.Query(
            "SELECT product_id AS id FROM schedule_products WHERE schedule_id=$1", id)).Select(x => x.Id).ToArray());
    });

    public Task SaveSchedule(int user, int id, ScheduleForm form, Upload? image) => As(user, async db =>
    {
        var seller = await VerifiedStore(db, user);
        var update = id > 0;
        var previous = update ? Required(await db.One("SELECT * FROM schedules WHERE id=$1 AND seller_id=$2 FOR UPDATE", id, seller),
            "This schedule is unavailable.") : null;
        Need(form.SellDate.HasValue && (form.SellDate >= CampusToday() ||
            (update && ParseDate(previous?["sell_date"]) == form.SellDate)),
            "Choose today or a future selling date.");
        Need(form.StartTime.HasValue && form.EndTime.HasValue && form.EndTime > form.StartTime, "End time must be after start time.");
        Need(ScheduleStatus.Contains(form.Status), "Choose a valid status.");
        Need(await Exists(db, "SELECT id FROM selling_areas WHERE id=$1 AND (is_active OR id=$2)", form.AreaId,
            previous?.Int("area_id")), "Choose an active selling area.");
        var selected = form.ProductIds.Distinct().ToArray();
        Need(selected.Length <= 100, "Choose up to 100 products for a schedule.");
        if (selected.Length > 0)
        {
            var eligible = await db.Query("""
                SELECT id FROM products WHERE id=ANY($1) AND seller_id=$2 AND NOT is_hidden ORDER BY id FOR KEY SHARE
                """, selected, seller);
            Need(eligible.Count == selected.Length, "Only your visible products can be added.");
        }
        var previousImage = previous?["promo_image_url"];
        var imageId = await SaveUpload(db, user, "image", image) ?? (form.RemoveImage ? null : previousImage);
        object?[] data = [seller, form.AreaId, form.SellDate, form.StartTime, form.EndTime, form.Status,
            Clean(form.Stall), Clean(form.Location), Clean(form.Announcement), imageId];
        if (update)
        {
            await db.Execute("""
                UPDATE schedules SET area_id=$2,sell_date=$3,start_time=$4,end_time=$5,status=$6::schedule_status,
                  stall_label=$7,location_note=$8,announcement_text=$9,promo_image_url=$10
                WHERE seller_id=$1 AND id=$11
                """, [..data, id]);
            await db.Execute("DELETE FROM schedule_products WHERE schedule_id=$1", id);
            await NotifyFollowers(db, seller, "schedule_changed",
                form.Status == "cancelled" ? "A seller you follow cancelled a selling schedule." : "A seller you follow updated a selling schedule.", true);
        }
        else
        {
            id = (await db.One("""
                INSERT INTO schedules(seller_id,area_id,sell_date,start_time,end_time,status,stall_label,
                    location_note,announcement_text,promo_image_url)
                VALUES($1,$2,$3,$4,$5,$6::schedule_status,$7,$8,$9,$10) RETURNING id
                """, data))!.Id;
            if (Clean(form.Announcement) is { } announcement)
                await NotifyFollowers(db, seller, "announcement", "New booth announcement: " + announcement, false);
        }
        if (selected.Length > 0)
            await db.Execute("INSERT INTO schedule_products(schedule_id,product_id) SELECT $1::int,id FROM unnest($2::int[]) AS items(id)", id, selected);
        if (previousImage != imageId)
            await RemoveUpload(db, previousImage);
        return true;
    });

    public Task CancelSchedule(int user, int id) => As(user, async db =>
    {
        var row = await db.One("""
            UPDATE schedules sc SET status='cancelled' FROM seller_profiles s
            WHERE s.id=sc.seller_id AND s.user_id=$1 AND sc.id=$2 AND sc.status<>'cancelled' RETURNING sc.seller_id
            """, user, id);
        if (row is not null)
            await NotifyFollowers(db, row.Int("seller_id"), "schedule_changed", "A seller you follow cancelled a selling schedule.", true);
        return true;
    });

    public Task ConfirmPurchase(int user, string email) => As(user, async db =>
    {
        var seller = await VerifiedStore(db, user);
        var buyer = Required(await db.One("SELECT id FROM users WHERE normalized_email=normalize_account_email($1) AND id<>$2 AND status='active' AND role<>'admin'",
            Email(email), user), "Enter the email of an active buyer other than yourself.");
        await db.Execute("INSERT INTO confirmed_transactions(seller_id,buyer_id) VALUES($1,$2)", seller, buyer.Id);
        await Notify(db, buyer.Id, "purchase_confirmed", "A seller confirmed your purchase. Open the seller's profile to leave a review.");
        return true;
    });

    private static DateOnly? ParseDate(string? date) => DateOnly.TryParse(date, out var value) ? value : null;
    public static DateOnly CampusToday() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
}
