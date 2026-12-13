using Microsoft.AspNetCore.Identity;
using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed class RuleException(string message) : Exception(message);
public sealed record Upload(string Type, byte[] Content);

public sealed partial class Marketplace(Database database, PasswordHasher<string> hasher)
{
    private static readonly string[] Availability = ["available", "unavailable", "out_of_stock"];
    private static readonly string[] ScheduleStatus = ["scheduled", "available", "temporarily_unavailable", "finished", "cancelled"];
    private static readonly string[] ReportReasons = ["misleading_spam", "inappropriate", "scam", "wrong_info", "refused_confirmation", "other"];

    private T Run<T>(int id, string role, Func<Session, T> work) => database.Run(id, role, work);

    private T As<T>(int id, Func<Session, T> work) => Run(id, "member", work);

    private T Admin<T>(int id, Func<Session, T> work, bool updateActor = false) => Run(id, "admin", db =>
    {
        var actorQuery = "SELECT id FROM users WHERE id=$1 AND role='admin' AND status='active'";
        Need(db.One(actorQuery + (updateActor ? " FOR UPDATE" : " FOR SHARE"), id) is not null,
            "Administrator access is required.");
        return work(db);
    });

    private static void Need(bool condition, string message)
    {
        if (!condition)
            throw new RuleException(message);
    }

    private static bool Exists(Session db, string sql, params object?[] args) => db.One(sql, args) is not null;
    private static Row Required(Row? row, string message) => row ?? throw new RuleException(message);
    private static string Email(string email) => email.Trim().ToLowerInvariant();
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static List<Row> Categories(Session db) => db.Query("SELECT * FROM categories ORDER BY id");
    private static List<Row> Areas(Session db) => db.Query("SELECT * FROM selling_areas WHERE is_active ORDER BY name");
    public (List<Row> Categories, List<Row> Areas) Reference() => Run(0, "guest", db => (Categories(db), Areas(db)));

    public Row? Session(int id) => Run(id, "member", db =>
        db.One("SELECT id, first_name, role, session_version FROM users WHERE id=$1 AND status='active'", id));

    public Row? Authenticate(LoginForm form) => Run(0, "guest", db =>
    {
        var account = db.One("SELECT id, first_name, role, password_hash, session_version FROM users WHERE lower(email)=$1 AND status='active'", Email(form.Email));
        if (account is null)
            return null;
        var hash = account["password_hash"];
        if (hash.Length == 0)
            return null;
        if (hash.StartsWith("$2", StringComparison.Ordinal))
            return db.One("SELECT crypt($1, $2)=$2 AS matches", form.Password, hash)!.True("matches") ? account : null;
        return hasher.VerifyHashedPassword("", hash, form.Password) != PasswordVerificationResult.Failed ? account : null;
    });

    public Row Register(RegisterForm form)
    {
        Need(form.AcceptTerms, "Accept the Terms of Use and Privacy Notice to create an account.");
        try
        {
            return Run(0, "guest", db => db.One("""
                INSERT INTO users(first_name,last_name,email,password_hash,accepted_terms_at)
                VALUES($1,$2,$3,$4,now()) RETURNING id,first_name,role,session_version
                """, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email), hasher.HashPassword("", form.Password))!);
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    public Row? Personal(int id) => As(id, db => db.One("""
        SELECT first_name,last_name,email,notify_schedule_reminders,notify_followed_listings,
               google_subject IS NOT NULL AS google_connected FROM users WHERE id=$1
        """, id));

    public void UpdateAccount(int id, ProfileForm form)
    {
        try
        {
            As(id, db => db.One("""
                UPDATE users SET first_name=$2,last_name=$3,email=$4 WHERE id=$1 AND status='active' RETURNING id
                """, id, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email)));
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    public void Preferences(int id, bool schedules, bool listings) => As(id, db =>
        db.One("UPDATE users SET notify_schedule_reminders=$2,notify_followed_listings=$3 WHERE id=$1 RETURNING id",
            id, schedules, listings));

    public List<Row> Notifications(int id) => As(id, db => db.Query(
        "SELECT * FROM notifications WHERE user_id=$1 ORDER BY created_at DESC,id DESC LIMIT 100", id));

    public void ReadNotifications(int id) => As(id, db =>
        db.One("UPDATE notifications SET is_read=true WHERE user_id=$1 AND NOT is_read RETURNING id", id));

    public List<Row> Following(int id) => As(id, db => db.Query("""
        SELECT s.id,s.business_name,s.description FROM follows f JOIN public_seller_profiles s ON s.id=f.seller_id
        WHERE f.user_id=$1 ORDER BY s.business_name
        """, id));

    public void DeleteAccount(int id) => As(id, db =>
    {
        Need(Exists(db, "SELECT id FROM users WHERE id=$1 AND role<>'admin' AND status='active' FOR UPDATE", id),
            "This account cannot be deleted here.");
        AnonymizeAccount(db, id);
        return true;
    });

    private static void AnonymizeAccount(Session db, int id)
    {
        db.Execute("""
            UPDATE users SET first_name='Deleted',last_name='User',email='deleted-'||id||'@deleted.invalid',
            password_hash='x',status='deleted',notify_schedule_reminders=false,notify_followed_listings=false,accepted_terms_at=NULL,
            google_subject=NULL,session_version=session_version+1
            WHERE id=$1
            """, id);
        db.Execute("""
            UPDATE seller_profiles SET is_public=false,business_name='Deleted seller '||id,avatar_url=NULL,cover_url=NULL,
            description=NULL,contact_info=NULL WHERE user_id=$1
            """, id);
        db.Execute("DELETE FROM social_links WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        db.Execute("DELETE FROM qr_codes WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        db.Execute("DELETE FROM follows WHERE user_id=$1 OR seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        db.Execute("DELETE FROM notifications WHERE user_id=$1", id);
        db.Execute("DELETE FROM uploads WHERE user_id=$1", id);
        db.Execute("UPDATE permits SET file_url='',permit_number=NULL WHERE application_id IN (SELECT id FROM seller_applications WHERE user_id=$1)", id);
    }

    internal static void Notify(Session db, int id, string type, string message) =>
        db.Execute("INSERT INTO notifications(user_id,type,message) VALUES($1,$2,$3)", id, type, message);

    private static void NotifyFollowers(Session db, int seller, string type, string message, bool schedule) =>
        db.Execute("""
            INSERT INTO notifications(user_id,type,message)
            SELECT u.id,$2,$3 FROM follows f JOIN users u ON u.id=f.user_id
            WHERE f.seller_id=$1 AND u.status='active' AND
                CASE WHEN $4::boolean THEN u.notify_schedule_reminders ELSE u.notify_followed_listings END
            """, seller, type, message, schedule);

    public void SendReminders() => Run(0, "service", db =>
    {
        db.Execute("""
            WITH due AS (
                SELECT sc.id, f.user_id, sc.sell_date, s.business_name, a.name AS area
                FROM public_schedules sc JOIN public_seller_profiles s ON s.id=sc.seller_id
                JOIN follows f ON f.seller_id=s.id JOIN users u ON u.id=f.user_id
                JOIN selling_areas a ON a.id=sc.area_id
                WHERE sc.sell_date=CURRENT_DATE AND sc.end_time>LOCALTIME
                  AND sc.status IN ('scheduled','available','temporarily_unavailable')
                  AND u.status='active' AND u.notify_schedule_reminders
            ), added AS (
                INSERT INTO schedule_reminders_sent(schedule_id,user_id,sell_date)
                SELECT id,user_id,sell_date FROM due ON CONFLICT DO NOTHING
                RETURNING schedule_id,user_id,sell_date
            )
            INSERT INTO notifications(user_id,type,message)
            SELECT due.user_id,'schedule_reminder',due.business_name||' is scheduled today at '||due.area||'.'
            FROM due JOIN added ON added.schedule_id=due.id AND added.user_id=due.user_id AND added.sell_date=due.sell_date
            """);
        return true;
    });
}

public sealed class ScheduleReminders(IServiceScopeFactory scopes, ILogger<ScheduleReminders> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<Marketplace>().SendReminders();
            }
            catch (Exception error)
            {
                logger.LogError(error, "Could not create upcoming schedule reminders.");
            }
        }
    }
}
