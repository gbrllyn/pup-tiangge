using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public List<Row> AdminList(int admin, string section, string? filter, string? keyword) => Admin(admin, db =>
    {
        var q = Pattern(Clean(keyword));
        return section switch
        {
            "dashboard" => db.Query("""
                SELECT (SELECT count(*) FROM seller_applications a JOIN users u ON u.id=a.user_id
                         WHERE a.status='pending' AND u.status<>'deleted') AS pending,
                       (SELECT count(*) FROM reports WHERE status='open') AS reports,
                       (SELECT count(*) FROM active_sellers s WHERE EXISTS (
                         SELECT 1 FROM seller_applications a JOIN permits p ON p.application_id=a.id
                         WHERE a.user_id=s.user_id AND a.status='verified'
                         GROUP BY a.user_id HAVING max(p.valid_until) BETWEEN CURRENT_DATE AND CURRENT_DATE+30)) AS expiring
                """),
            "applications" => db.Query("""
                SELECT a.*,s.business_name,u.first_name,u.last_name
                FROM seller_applications a JOIN users u ON u.id=a.user_id
                LEFT JOIN seller_profiles s ON s.user_id=a.user_id
                WHERE ($1::text IS NULL OR a.status::text=$1)
                  AND (a.status<>'pending' OR u.status<>'deleted')
                  AND ($2::text IS NULL OR s.business_name ILIKE $2 OR concat_ws(' ',u.first_name,u.last_name) ILIKE $2)
                ORDER BY (a.status='pending') DESC,a.submitted_at DESC,a.id DESC LIMIT 150
                """, Clean(filter), q),
            "reports" => db.Query("""
                SELECT r.*,s.business_name,
                    CASE WHEN review_id IS NOT NULL THEN 'Review' WHEN product_id IS NOT NULL THEN 'Listing' ELSE 'Seller' END AS target
                FROM reports r JOIN seller_profiles s ON s.id=r.seller_id
                WHERE ($1::text IS NULL OR r.status::text=$1) AND ($2::text IS NULL OR s.business_name ILIKE $2 OR r.reason ILIKE $2)
                ORDER BY (r.status='open') DESC,r.created_at DESC,r.id DESC LIMIT 150
                """, Clean(filter), q),
            "users" => db.Query("""
                SELECT * FROM admin_user_list WHERE ($1::text IS NULL OR role::text=$1 OR status::text=$1)
                AND ($2::text IS NULL OR concat_ws(' ',first_name,last_name,email) ILIKE $2)
                ORDER BY created_at DESC,id DESC LIMIT 150
                """, Clean(filter), q),
            "products" => db.Query("""
                SELECT p.*,s.business_name FROM products p JOIN seller_profiles s ON s.id=p.seller_id
                WHERE ($1::text IS NULL OR p.name ILIKE $1 OR s.business_name ILIKE $1)
                ORDER BY p.created_at DESC,p.id DESC LIMIT 150
                """, q),
            "schedules" => db.Query("""
                SELECT sc.*,s.business_name,a.name AS area FROM schedules sc JOIN seller_profiles s ON s.id=sc.seller_id
                JOIN selling_areas a ON a.id=sc.area_id WHERE ($1::text IS NULL OR s.business_name ILIKE $1 OR a.name ILIKE $1)
                ORDER BY sc.sell_date DESC,sc.id DESC LIMIT 150
                """, q),
            "logs" => db.Query("""
                SELECT l.*,concat_ws(' ',u.first_name,u.last_name) AS administrator
                FROM admin_logs l JOIN users u ON u.id=l.admin_id
                WHERE ($1::text IS NULL OR l.target_type=$1) ORDER BY l.created_at DESC,l.id DESC LIMIT 150
                """, Clean(filter)),
            "categories" => db.Query("SELECT * FROM categories WHERE ($1::text IS NULL OR name ILIKE $1) ORDER BY name", q),
            "areas" => db.Query("SELECT * FROM selling_areas WHERE ($1::text IS NULL OR name ILIKE $1) ORDER BY is_active DESC,name", q),
            "sellers" => db.Query("""
                SELECT s.*,u.email FROM seller_profiles s JOIN users u ON u.id=s.user_id
                WHERE ($1::text IS NULL OR s.business_name ILIKE $1) ORDER BY s.business_name LIMIT 150
                """, q),
            _ => throw new RuleException("This management section is unavailable.")
        };
    });

    public Row? AdminApplication(int admin, int id) => Admin(admin, db =>
    {
        var application = db.One(ApplicationDetails, id);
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

    public void Decide(int admin, int id, string decision, string? note) => Admin(admin, db =>
    {
        Need(decision is "verified" or "rejected" or "needs_correction", "Choose a verification decision.");
        Need(decision == "verified" || Clean(note) is not null, "Explain why the application was rejected or needs corrections.");
        Need(note is null || note.Length <= 2000, "Keep the note within 2,000 characters.");
        var initial = Required(db.One("SELECT user_id FROM seller_applications WHERE id=$1", id), "Application is unavailable.");
        var user = initial.Int("user_id");
        Need(Exists(db, "SELECT id FROM users WHERE id=$1 AND status='active' AND role<>'admin' FOR UPDATE", user), "Applicant is unavailable.");
        var application = Required(db.One(ApplicationDetails + " FOR UPDATE OF a", id), "Application is unavailable.");
        Need(application["status"] == "pending", "Only pending applications can be reviewed.");
        if (decision == "verified")
        {
            var until = ParseDate(application["valid_until"]);
            var from = ParseDate(application["valid_from"]);
            Need(until >= CampusToday() && (from is null || until > from) &&
                application["file_url"].Length > 0 && application["business_name"].Length > 0,
                "Approval requires a seller profile and a valid permit on file.");
            db.Execute("UPDATE users SET role='seller' WHERE id=$1 AND role='buyer'", user);
            db.Execute("UPDATE seller_profiles SET is_public=true WHERE user_id=$1", user);
        }
        db.Execute("""
            UPDATE seller_applications SET status=$2::verification_status,reviewed_by=$3,reviewed_at=now(),admin_note=$4 WHERE id=$1
            """, id, decision, admin, Clean(note));
        Notify(db, user, "application_" + decision, $"Your seller application is {Display.Label(decision).ToLowerInvariant()}." +
            (Clean(note) is { } text ? " " + text : ""));
        Log(db, admin, "application_" + decision, "seller_application", id);
        return true;
    });

    public Row? AdminReport(int admin, int id) => Admin(admin, db => db.One("""
        SELECT r.*,s.business_name,s.user_id AS seller_user_id,p.name AS product_name,
          v.comment AS review_comment,v.rating,concat_ws(' ',u.first_name,u.last_name) AS reporter,
          (SELECT count(DISTINCT other.reporter_id) FROM reports other WHERE
            other.seller_id=r.seller_id AND other.product_id IS NOT DISTINCT FROM r.product_id
            AND other.review_id IS NOT DISTINCT FROM r.review_id) AS reporters
        FROM reports r JOIN seller_profiles s ON s.id=r.seller_id JOIN users u ON u.id=r.reporter_id
        LEFT JOIN products p ON p.id=r.product_id LEFT JOIN reviews v ON v.id=r.review_id WHERE r.id=$1
        """, id));

    public void ResolveReport(int admin, int id, string action, string? note) => Admin(admin, db =>
    {
        Need(action is "dismiss" or "resolve" or "hide_review" or "hide_product" or "suspend_seller", "Choose a report action.");
        Need(Clean(note) is not null && note!.Length <= 2000, "Record a decision note of up to 2,000 characters.");
        var report = Required(db.One("SELECT * FROM reports WHERE id=$1 AND status='open' FOR UPDATE", id),
            "This report has already been closed or is unavailable.");
        switch (action)
        {
            case "hide_review":
                Need(int.TryParse(report["review_id"], out var review), "This report has no review.");
                db.Execute("UPDATE reviews SET status='hidden' WHERE id=$1", review);
                Log(db, admin, action, "review", review);
                break;
            case "hide_product":
                Need(int.TryParse(report["product_id"], out var product), "This report has no product.");
                db.Execute("UPDATE products SET is_hidden=true WHERE id=$1", product);
                Log(db, admin, action, "product", product);
                break;
            case "suspend_seller":
                var seller = Required(db.One("SELECT user_id FROM seller_profiles WHERE id=$1", report.Int("seller_id")), "Seller is unavailable.");
                ChangeUser(db, admin, seller.Int("user_id"), true);
                break;
        }
        db.Execute("UPDATE reports SET status=$2::report_status,reviewed_by=$3,action_taken=$4 WHERE id=$1",
            id, action == "dismiss" ? "dismissed" : "resolved", admin, Display.Label(action) + " — " + note!.Trim());
        Log(db, admin, action + "_report", "report", id);
        return true;
    });

    private static void Log(Session db, int admin, string action, string type, int id) =>
        db.Execute("INSERT INTO admin_logs(admin_id,action,target_type,target_id) VALUES($1,$2,$3,$4)", admin, action, type, id);

    public void ChangeUser(int admin, int id, bool suspend) => Admin(admin, db =>
    {
        ChangeUser(db, admin, id, suspend);
        return true;
    });

    private static void ChangeUser(Session db, int admin, int id, bool suspend)
    {
        Need(Exists(db, """
            UPDATE users SET status=$2::user_status,
                session_version=session_version+CASE WHEN $2::user_status='suspended' THEN 1 ELSE 0 END
            WHERE id=$1 AND role<>'admin' AND status<>'deleted' RETURNING id
            """, id, suspend ? "suspended" : "active"), "This account cannot be restricted.");
        Log(db, admin, suspend ? "suspend_user" : "restore_user", "user", id);
    }

    public Row? AdminAccount(int admin, int id) => Admin(admin, db => db.One("""
        SELECT id,first_name,last_name,email,role,status FROM users
        WHERE id=$1 AND (role<>'admin' OR id=$2) AND status<>'deleted'
        """, id, admin));

    public void AdminUpdateAccount(int admin, int id, AdminAccountForm form)
    {
        try
        {
            Admin(admin, db =>
            {
                var password = form.NewPassword is null ? null : hasher.HashPassword("", form.NewPassword);
                Need(Exists(db, """
                    UPDATE users SET first_name=$3,last_name=$4,email=$5,
                        password_hash=COALESCE($6,password_hash),
                        session_version=session_version+CASE WHEN $6::text IS NULL THEN 0 ELSE 1 END
                    WHERE id=$1 AND (role<>'admin' OR id=$2) AND status<>'deleted' RETURNING id
                    """, id, admin, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email), password),
                    "This account is unavailable.");
                Log(db, admin, "edit_user", "user", id);
                if (password is not null)
                    Log(db, admin, "reset_password", "user", id);
                return true;
            }, updateActor: admin == id);
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    public void AdminDeleteAccount(int admin, int id) => Admin(admin, db =>
    {
        Need(Exists(db, "SELECT id FROM users WHERE id=$1 AND role<>'admin' AND status<>'deleted' FOR UPDATE", id),
            "This account cannot be deleted.");
        AnonymizeAccount(db, id);
        Log(db, admin, "delete_user", "user", id);
        return true;
    });

    public void ModerateListing(int admin, string section, int id, bool hide) => Admin(admin, db =>
    {
        var changed = section switch
        {
            "products" => db.One("UPDATE products SET is_hidden=$2 WHERE id=$1 RETURNING id", id, hide),
            "schedules" when hide => db.One("UPDATE schedules SET status='cancelled' WHERE id=$1 RETURNING id", id),
            _ => null
        };
        Need(changed is not null, "The listing is unavailable.");
        Log(db, admin, section == "schedules" ? "cancel_schedule" : hide ? "hide_product" : "restore_product",
            section == "schedules" ? "schedule" : "product", id);
        return true;
    });

    public void SaveReference(int admin, string section, int id, ReferenceForm form)
    {
        try
        {
            Admin(admin, db =>
            {
                var row = (section, id > 0) switch
                {
                    ("categories", true) => db.One("""
                        UPDATE categories SET name=$2,short_name=$3,description=$4 WHERE id=$1 RETURNING id
                        """, id, form.Name.Trim(), Clean(form.ShortName), Clean(form.Description)),
                    ("categories", false) => db.One("""
                        INSERT INTO categories(name,short_name,description) VALUES($1,$2,$3) RETURNING id
                        """, form.Name.Trim(), Clean(form.ShortName), Clean(form.Description)),
                    ("areas", true) => db.One("""
                        UPDATE selling_areas SET name=$2,description=$3,is_active=$4 WHERE id=$1 RETURNING id
                        """, id, form.Name.Trim(), Clean(form.Description), form.Active),
                    ("areas", false) => db.One("""
                        INSERT INTO selling_areas(name,description,is_active) VALUES($1,$2,$3) RETURNING id
                        """, form.Name.Trim(), Clean(form.Description), form.Active),
                    _ => null
                };
                Log(db, admin, id > 0 ? "edit_" + section : "add_" + section, section,
                    Required(row, "Catalog item is unavailable.").Id);
                return true;
            });
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("A catalog item already uses this name.");
        }
    }

    public void AdminQr(int admin, int seller, Upload? upload) => Admin(admin, db =>
    {
        var store = Required(db.One("SELECT id,user_id FROM seller_profiles WHERE id=$1 FOR UPDATE", seller), "Seller profile is unavailable.");
        if (upload is not null)
            Need(Exists(db, "SELECT id FROM active_sellers WHERE id=$1", seller), "The seller needs a valid permit.");
        ChangeQr(db, store.Int("user_id"), seller, upload);
        Log(db, admin, upload is null ? "remove_qr" : "replace_qr", "seller", seller);
        return true;
    });
}
