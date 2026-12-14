using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public Task<List<Row>> AdminList(int admin, string section, string? filter, string? keyword, int limit, int offset = 0) => Admin(admin, async db =>
    {
        var q = Pattern(Clean(keyword));
        return section switch
        {
            "dashboard" => await db.Query("""
                SELECT (SELECT count(*) FROM seller_applications a JOIN users u ON u.id=a.user_id
                         WHERE a.status='pending' AND u.status<>'deleted') AS pending,
                       (SELECT count(*) FROM reports WHERE status='open') AS reports,
                       (SELECT count(*) FROM active_sellers s WHERE EXISTS (
                         SELECT 1 FROM seller_applications a JOIN permits p ON p.application_id=a.id
                         WHERE a.user_id=s.user_id AND a.status='verified'
                         GROUP BY a.user_id HAVING max(p.valid_until) BETWEEN CURRENT_DATE AND CURRENT_DATE+30)) AS expiring
                """),
            "applications" => await db.Query("""
                SELECT a.*,s.business_name,u.first_name,u.last_name
                FROM seller_applications a JOIN users u ON u.id=a.user_id
                LEFT JOIN seller_profiles s ON s.user_id=a.user_id
                WHERE ($1::text IS NULL OR a.status::text=$1)
                  AND (a.status<>'pending' OR u.status<>'deleted')
                  AND ($2::text IS NULL OR s.business_name ILIKE $2 OR concat_ws(' ',u.first_name,u.last_name) ILIKE $2)
                ORDER BY (a.status='pending') DESC,a.submitted_at DESC,a.id DESC LIMIT $3 OFFSET $4
                """, Clean(filter), q, limit, offset),
            "reports" => await db.Query("""
                SELECT r.*,s.business_name,
                    CASE WHEN review_id IS NOT NULL THEN 'Review' WHEN product_id IS NOT NULL THEN 'Listing' ELSE 'Seller' END AS target
                FROM reports r JOIN seller_profiles s ON s.id=r.seller_id
                WHERE ($1::text IS NULL OR r.status::text=$1) AND ($2::text IS NULL OR s.business_name ILIKE $2 OR r.reason::text ILIKE $2)
                ORDER BY (r.status='open') DESC,r.created_at DESC,r.id DESC LIMIT $3 OFFSET $4
                """, Clean(filter), q, limit, offset),
            "users" => await db.Query("""
                SELECT * FROM admin_user_list WHERE ($1::text IS NULL OR role::text=$1 OR status::text=$1)
                AND ($2::text IS NULL OR concat_ws(' ',first_name,last_name,email) ILIKE $2)
                ORDER BY created_at DESC,id DESC LIMIT $3 OFFSET $4
                """, Clean(filter), q, limit, offset),
            "products" => await db.Query("""
                SELECT p.id,p.name,p.is_hidden,p.availability,s.business_name FROM products p JOIN seller_profiles s ON s.id=p.seller_id
                WHERE ($1::text IS NULL OR p.name ILIKE $1 OR s.business_name ILIKE $1)
                ORDER BY p.created_at DESC,p.id DESC LIMIT $2 OFFSET $3
                """, q, limit, offset),
            "schedules" => await db.Query("""
                SELECT sc.id,sc.sell_date,sc.status,s.business_name,coalesce(a.name,sc.location_note,'Location unspecified') AS area FROM schedules sc JOIN seller_profiles s ON s.id=sc.seller_id
                LEFT JOIN selling_areas a ON a.id=sc.area_id WHERE ($1::text IS NULL OR s.business_name ILIKE $1 OR a.name ILIKE $1)
                ORDER BY sc.sell_date DESC,sc.id DESC LIMIT $2 OFFSET $3
                """, q, limit, offset),
            "logs" => await db.Query("""
                SELECT l.*,concat_ws(' ',u.first_name,u.last_name) AS administrator
                FROM admin_logs l JOIN users u ON u.id=l.admin_id
                WHERE ($1::text IS NULL OR l.target_type=$1) ORDER BY l.created_at DESC,l.id DESC LIMIT $2 OFFSET $3
                """, Clean(filter), limit, offset),
            "categories" => await db.Query("SELECT * FROM categories WHERE ($1::text IS NULL OR name ILIKE $1) ORDER BY name,id LIMIT $2 OFFSET $3", q, limit, offset),
            "areas" => await db.Query("SELECT * FROM selling_areas WHERE ($1::text IS NULL OR name ILIKE $1) ORDER BY is_active DESC,name,id LIMIT $2 OFFSET $3", q, limit, offset),
            "sellers" => await db.Query("""
                SELECT s.*,u.email FROM seller_profiles s JOIN users u ON u.id=s.user_id
                WHERE ($1::text IS NULL OR s.business_name ILIKE $1) ORDER BY s.business_name,s.id LIMIT $2 OFFSET $3
                """, q, limit, offset),
            _ => throw new RuleException("This management section is unavailable.")
        };
    });

    public Task<Row?> AdminReference(int admin, string section, int id) => Admin(admin, db => section switch
    {
        "categories" => db.One("SELECT id,name,short_name,description FROM categories WHERE id=$1", id),
        "areas" => db.One("SELECT id,name,description,is_active FROM selling_areas WHERE id=$1", id),
        _ => Task.FromResult<Row?>(null)
    });

    public Task<Row?> AdminApplication(int admin, int id) => Admin(admin, async db =>
    {
        var application = await db.One(ApplicationDetails, id);
        return application;
    });

    private const string ApplicationDetails = """
        SELECT a.*,p.id AS permit_id,p.permit_number,p.file_url,p.valid_from,p.valid_until,
          s.business_name,s.description,s.contact_info,c.name AS category,u.first_name,u.last_name,u.email
        FROM seller_applications a JOIN users u ON u.id=a.user_id
        LEFT JOIN seller_profiles s ON s.user_id=a.user_id LEFT JOIN categories c ON c.id=s.primary_category_id
        LEFT JOIN LATERAL (SELECT * FROM permits WHERE application_id=a.id ORDER BY id DESC LIMIT 1) p ON true
        WHERE a.id=$1
        """;

    public Task Decide(int admin, int id, string decision, string? note) => Admin(admin, async db =>
    {
        Need(decision is "verified" or "rejected" or "needs_correction", "Choose a verification decision.");
        Need(decision == "verified" || Clean(note) is not null, "Explain why the application was rejected or needs corrections.");
        Need(note is null || note.Length <= 2000, "Keep the note within 2,000 characters.");
        var initial = Required(await db.One("SELECT user_id FROM seller_applications WHERE id=$1", id), "Application is unavailable.");
        var user = initial.Int("user_id");
        Need(await Exists(db, "SELECT id FROM users WHERE id=$1 AND status='active' AND role<>'admin' FOR UPDATE", user), "Applicant is unavailable.");
        var application = Required(await db.One(ApplicationDetails + " FOR UPDATE OF a", id), "Application is unavailable.");
        Need(application["status"] == "pending", "Only pending applications can be reviewed.");
        if (decision == "verified")
        {
            var until = ParseDate(application["valid_until"]);
            var from = ParseDate(application["valid_from"]);
            Need(until >= CampusToday() && (from is null || until > from) &&
                application["file_url"].Length > 0 && application["business_name"].Length > 0,
                "Approval requires a seller profile and a valid permit on file.");
            await db.Execute("UPDATE users SET role='seller' WHERE id=$1 AND role='buyer'", user);
            await db.Execute("UPDATE seller_profiles SET is_public=true WHERE user_id=$1", user);
        }
        await db.Execute("""
            UPDATE seller_applications SET status=$2::verification_status,reviewed_by=$3,reviewed_at=now(),admin_note=$4 WHERE id=$1
            """, id, decision, admin, Clean(note));
        await Notify(db, user, "application_" + decision, $"Your seller application is {Display.Label(decision).ToLowerInvariant()}." +
            (Clean(note) is { } text ? " " + text : ""));
        await Log(db, admin, "application_" + decision, "seller_application", id);
        return true;
    });

    public Task<Row?> AdminReport(int admin, int id) => Admin(admin, async db => await db.One("""
        SELECT r.*,s.business_name,s.user_id AS seller_user_id,p.name AS product_name,
          v.comment AS review_comment,v.rating,concat_ws(' ',u.first_name,u.last_name) AS reporter,
          (SELECT count(DISTINCT other.reporter_id) FROM reports other WHERE
            other.seller_id=r.seller_id AND other.product_id IS NOT DISTINCT FROM r.product_id
            AND other.review_id IS NOT DISTINCT FROM r.review_id) AS reporters
        FROM reports r JOIN seller_profiles s ON s.id=r.seller_id JOIN users u ON u.id=r.reporter_id
        LEFT JOIN products p ON p.id=r.product_id LEFT JOIN reviews v ON v.id=r.review_id WHERE r.id=$1
        """, id));

    public Task ResolveReport(int admin, int id, string action, string? note) => Admin(admin, async db =>
    {
        Need(action is "dismiss" or "resolve" or "hide_review" or "hide_product" or "suspend_seller", "Choose a report action.");
        Need(Clean(note) is not null && note!.Length <= 2000, "Record a decision note of up to 2,000 characters.");
        var report = Required(await db.One("SELECT * FROM reports WHERE id=$1 AND status='open' FOR UPDATE", id),
            "This report has already been closed or is unavailable.");
        switch (action)
        {
            case "hide_review":
                Need(int.TryParse(report["review_id"], out var review), "This report has no review.");
                await db.Execute("UPDATE reviews SET status='hidden' WHERE id=$1", review);
                await Log(db, admin, action, "review", review);
                break;
            case "hide_product":
                Need(int.TryParse(report["product_id"], out var product), "This report has no product.");
                await db.Execute("UPDATE products SET is_hidden=true WHERE id=$1", product);
                await Log(db, admin, action, "product", product);
                break;
            case "suspend_seller":
                var seller = Required(await db.One("SELECT user_id FROM seller_profiles WHERE id=$1", report.Int("seller_id")), "Seller is unavailable.");
                await ChangeUser(db, admin, seller.Int("user_id"), true);
                break;
        }
        await db.Execute("UPDATE reports SET status=$2::report_status,reviewed_by=$3,action_taken=$4 WHERE id=$1",
            id, action == "dismiss" ? "dismissed" : "resolved", admin, Display.Label(action) + " — " + note!.Trim());
        await Log(db, admin, action + "_report", "report", id);
        return true;
    });

    private static async Task Log(Session db, int admin, string action, string type, int id) =>
        await db.Execute("INSERT INTO admin_logs(admin_id,action,target_type,target_id) VALUES($1,$2,$3,$4)", admin, action, type, id);

    public Task ChangeUser(int admin, int id, bool suspend) => Admin(admin, async db =>
    {
        await ChangeUser(db, admin, id, suspend);
        return true;
    });

    private static async Task ChangeUser(Session db, int admin, int id, bool suspend)
    {
        Need(await Exists(db, """
            UPDATE users SET status=$2::user_status,
                session_version=session_version+CASE WHEN $2::user_status='suspended' THEN 1 ELSE 0 END
            WHERE id=$1 AND role<>'admin' AND status<>'deleted' RETURNING id
            """, id, suspend ? "suspended" : "active"), "This account cannot be restricted.");
        await Log(db, admin, suspend ? "suspend_user" : "restore_user", "user", id);
    }

    public Task<Row?> AdminAccount(int admin, int id) => Admin(admin, async db => await db.One("""
        SELECT id,first_name,last_name,email,role,status FROM users
        WHERE id=$1 AND (role<>'admin' OR id=$2) AND status<>'deleted'
        """, id, admin));

    public async Task AdminUpdateAccount(int admin, int id, AdminAccountForm form)
    {
        try
        {
            await Admin(admin, async db =>
            {
                var password = form.NewPassword is null ? null : hasher.HashPassword("", form.NewPassword);
                Need(await Exists(db, """
                    UPDATE users SET first_name=$3,last_name=$4,email=$5,
                        password_hash=COALESCE($6,password_hash),
                        session_version=session_version+CASE WHEN $6::text IS NULL THEN 0 ELSE 1 END
                    WHERE id=$1 AND (role<>'admin' OR id=$2) AND status<>'deleted' RETURNING id
                    """, id, admin, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email), password),
                    "This account is unavailable.");
                await Log(db, admin, "edit_user", "user", id);
                if (password is not null)
                    await Log(db, admin, "reset_password", "user", id);
                return true;
            }, updateActor: admin == id);
        }
        catch (PostgresException error) when (IsDuplicateEmail(error))
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    public Task AdminDeleteAccount(int admin, int id) => Admin(admin, async db =>
    {
        Need(await Exists(db, "SELECT id FROM users WHERE id=$1 AND role<>'admin' AND status<>'deleted' FOR UPDATE", id),
            "This account cannot be deleted.");
        await AnonymizeAccount(db, id);
        await Log(db, admin, "delete_user", "user", id);
        return true;
    });

    public Task ModerateListing(int admin, string section, int id, bool hide) => Admin(admin, async db =>
    {
        var changed = section switch
        {
            "products" => await db.One("UPDATE products SET is_hidden=$2 WHERE id=$1 RETURNING id", id, hide),
            "schedules" when hide => await db.One("UPDATE schedules SET status='cancelled' WHERE id=$1 RETURNING id", id),
            _ => null
        };
        Need(changed is not null, "The listing is unavailable.");
        await Log(db, admin, section == "schedules" ? "cancel_schedule" : hide ? "hide_product" : "restore_product",
            section == "schedules" ? "schedule" : "product", id);
        return true;
    });

    public async Task SaveReference(int admin, string section, int id, ReferenceForm form)
    {
        try
        {
            await Admin(admin, async db =>
            {
                var row = (section, id > 0) switch
                {
                    ("categories", true) => await db.One("""
                        UPDATE categories SET name=$2,short_name=$3,description=$4 WHERE id=$1 RETURNING id
                        """, id, form.Name.Trim(), Clean(form.ShortName), Clean(form.Description)),
                    ("categories", false) => await db.One("""
                        INSERT INTO categories(name,short_name,description) VALUES($1,$2,$3) RETURNING id
                        """, form.Name.Trim(), Clean(form.ShortName), Clean(form.Description)),
                    ("areas", true) => await db.One("""
                        UPDATE selling_areas SET name=$2,description=$3,is_active=$4 WHERE id=$1 RETURNING id
                        """, id, form.Name.Trim(), Clean(form.Description), form.Active),
                    ("areas", false) => await db.One("""
                        INSERT INTO selling_areas(name,description,is_active) VALUES($1,$2,$3) RETURNING id
                        """, form.Name.Trim(), Clean(form.Description), form.Active),
                    _ => null
                };
                await Log(db, admin, id > 0 ? "edit_" + section : "add_" + section, section,
                    Required(row, "Catalog item is unavailable.").Id);
                return true;
            });
            cache.Remove(ReferenceCacheKey);
        }
        catch (PostgresException error) when (error.SqlState == "23505")
        {
            throw new RuleException("A catalog item already uses this name.");
        }
    }

    public Task AdminQr(int admin, int seller, Upload? upload) => Admin(admin, async db =>
    {
        var store = Required(await db.One("SELECT id,user_id FROM seller_profiles WHERE id=$1 FOR UPDATE", seller), "Seller profile is unavailable.");
        if (upload is not null)
            Need(await Exists(db, "SELECT id FROM active_sellers WHERE id=$1", seller), "The seller needs a valid permit.");
        await ChangeQr(db, store.Int("user_id"), seller, upload);
        await Log(db, admin, upload is null ? "remove_qr" : "replace_qr", "seller", seller);
        return true;
    });
}
