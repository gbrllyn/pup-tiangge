using Npgsql;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Identity;
using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed class RuleException(string message) : Exception(message);
public sealed record Upload(string Type, IFormFile File);

public sealed partial class Marketplace(Database database, PasswordHasher<string> hasher, IHttpContextAccessor http, IMemoryCache cache, NotificationQueue notifications)
{
    private static readonly string[] Availability = ["available", "unavailable", "out_of_stock"];
    private static readonly string[] ScheduleStatus = ["scheduled", "available", "temporarily_unavailable", "finished", "cancelled"];
    private static readonly string[] ReportReasons = ["misleading_spam", "inappropriate", "scam", "wrong_info", "refused_confirmation", "other"];

    private Task<T> Run<T>(int id, string role, Func<Session, Task<T>> work, CancellationToken cancellationToken = default) =>
        database.Run(id, role, work, cancellationToken.CanBeCanceled ? cancellationToken : http.HttpContext?.RequestAborted ?? default);

    private Task<T> As<T>(int id, Func<Session, Task<T>> work) => Run(id, "member", work);

    private Task<T> Admin<T>(int id, Func<Session, Task<T>> work, bool updateActor = false) => Run(id, "admin", async db =>
    {
        var actorQuery = "SELECT id FROM users WHERE id=$1 AND role='admin' AND status='active'";
        Need(await db.One(actorQuery + (updateActor ? " FOR UPDATE" : " FOR SHARE"), id) is not null,
            "Administrator access is required.");
        return await work(db);
    });

    private static void Need(bool condition, string message)
    {
        if (!condition)
            throw new RuleException(message);
    }

    private static async Task<bool> Exists(Session db, string sql, params object?[] args) => await db.One(sql, args) is not null;
    private static Row Required(Row? row, string message) => row ?? throw new RuleException(message);
    private static string Email(string email) => email.Trim();
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private const string ReferenceCacheKey = "marketplace-reference";
    public async Task<(List<Row> Categories, List<Row> Areas)> Reference(CancellationToken cancellationToken = default) =>
        (await cache.GetOrCreateAsync(ReferenceCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return Run(0, "guest", async db => (
                await db.Query("SELECT id,name,short_name,icon,description FROM categories ORDER BY id"),
                await db.Query("SELECT id,name,description FROM selling_areas WHERE is_active ORDER BY name,id")),
                cancellationToken);
        }))!;

    public Task<Row?> Session(int id, CancellationToken cancellationToken) => database.ActiveSession(id, cancellationToken);

    public Task<Row?> Authenticate(LoginForm form, CancellationToken cancellationToken) => Run(0, "guest", async db =>
    {
        var account = await db.One("""
            SELECT id,first_name,role,password_hash,session_version,failed_logins,
                   coalesce(lockout_until > now(),false) AS locked
            FROM users WHERE normalized_email=normalize_account_email($1) AND status='active'
            """, Email(form.Email));
        if (account is null || account.True("locked") || account["password_hash"].Length == 0)
            return null;

        var hash = account["password_hash"];
        var valid = hash.StartsWith("$2", StringComparison.Ordinal)
            ? (await db.One("SELECT crypt($1, $2)=$2 AS matches", form.Password, hash))!.True("matches")
            : hasher.VerifyHashedPassword("", hash, form.Password) != PasswordVerificationResult.Failed;
        if (!valid)
        {
            await db.Execute("""
                UPDATE users SET
                    failed_logins=CASE WHEN lockout_until<=now() OR failed_logins>=5 THEN 1 ELSE failed_logins+1 END,
                    lockout_until=CASE WHEN lockout_until IS NULL AND failed_logins=4 THEN now()+interval '5 minutes' ELSE NULL END
                WHERE id=$1 AND password_hash=$2 AND (lockout_until IS NULL OR lockout_until<=now())
                """, account.Id, hash);
            return null;
        }

        if (account.Int("failed_logins") == 0)
            return account;
        return await db.One("""
            UPDATE users SET failed_logins=0,lockout_until=NULL
            WHERE id=$1 AND password_hash=$2 AND status='active' AND (lockout_until IS NULL OR lockout_until<=now())
            RETURNING id,first_name,role,session_version
            """, account.Id, hash);
    }, cancellationToken);

    public Task<Row?> Personal(int id) => As(id, async db => await db.One("""
        SELECT first_name,last_name,email,notify_schedule_reminders,notify_followed_listings,
               google_subject IS NOT NULL AS google_connected FROM users WHERE id=$1
        """, id));

    public async Task UpdateAccount(int id, ProfileForm form)
    {
        try
        {
            await As(id, async db => await db.One("""
                UPDATE users SET first_name=$2,last_name=$3,email=$4 WHERE id=$1 AND status='active' RETURNING id
                """, id, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email)));
        }
        catch (PostgresException error) when (IsDuplicateEmail(error))
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    public Task Preferences(int id, bool schedules, bool listings) => As(id, async db =>
        await db.One("UPDATE users SET notify_schedule_reminders=$2,notify_followed_listings=$3 WHERE id=$1 RETURNING id",
            id, schedules, listings));

    public Task<List<Row>> Notifications(int id, ListPage paging) => As(id, db => db.Query("""
        SELECT id,type,message,created_at,is_read FROM notifications
        WHERE user_id=$1 ORDER BY created_at DESC,id DESC LIMIT $2 OFFSET $3
        """, id, paging.Limit, paging.Offset));

    public Task<bool> HasUnreadNotifications(int id) => As(id, db => Exists(db,
        "SELECT id FROM notifications WHERE user_id=$1 AND NOT is_read LIMIT 1", id));

    public Task ReadNotifications(int id) => As(id, async db =>
    {
        await db.Execute("UPDATE notifications SET is_read=true WHERE user_id=$1 AND NOT is_read", id);
        return true;
    });

    public Task<List<Row>> Following(int id, ListPage paging) => As(id, db => db.Query("""
        SELECT s.id,s.business_name FROM follows f JOIN public_seller_profiles s ON s.id=f.seller_id
        WHERE f.user_id=$1 ORDER BY s.business_name,s.id LIMIT $2 OFFSET $3
        """, id, paging.Limit, paging.Offset));

    public Task DeleteAccount(int id) => As(id, async db =>
    {
        Need(await Exists(db, "SELECT id FROM users WHERE id=$1 AND role<>'admin' AND status='active' FOR UPDATE", id),
            "This account cannot be deleted here.");
        await AnonymizeAccount(db, id);
        return true;
    });

    private static async Task AnonymizeAccount(Session db, int id)
    {
        await db.Execute("""
            UPDATE users SET first_name='Deleted',last_name='User',email='deleted-'||id||'@deleted.invalid',
            password_hash='x',status='deleted',notify_schedule_reminders=false,notify_followed_listings=false,accepted_terms_at=NULL,
            google_subject=NULL,session_version=session_version+1
            WHERE id=$1
            """, id);
        await db.Execute("""
            UPDATE seller_profiles SET is_public=false,business_name='Deleted seller '||id,avatar_url=NULL,cover_url=NULL,
            description=NULL,contact_info=NULL WHERE user_id=$1
            """, id);
        await db.Execute("DELETE FROM social_links WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        await db.Execute("DELETE FROM qr_codes WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        await db.Execute("DELETE FROM follows WHERE user_id=$1 OR seller_id IN (SELECT id FROM seller_profiles WHERE user_id=$1)", id);
        await db.Execute("DELETE FROM notifications WHERE user_id=$1", id);
        await db.Execute("DELETE FROM uploads WHERE user_id=$1", id);
        await db.Execute("UPDATE permits SET file_url='',permit_number=NULL WHERE application_id IN (SELECT id FROM seller_applications WHERE user_id=$1)", id);
    }

    internal static async Task Notify(Session db, int id, string type, string message) =>
        await db.Execute("INSERT INTO notifications(user_id,type,message) VALUES($1,$2,$3)", id, type, message);

    internal const int NotificationBatchSize = 500;

    private async Task NotifyFollowers(Session db, int seller, string type, string message, bool schedule)
    {
        await db.Execute("""
            INSERT INTO follower_notification_jobs(seller_id,type,message,schedule) VALUES($1,$2,$3,$4)
            """, seller, type, message, schedule);
        db.Committed += notifications.Wake;
    }

    public Task<int?> DeliverFollowerBatch(CancellationToken cancellationToken) => Run<int?>(0, "service", async db =>
    {
        var job = await db.One("""
            SELECT id,seller_id,type,message,schedule,last_user_id FROM follower_notification_jobs
            ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED
            """);
        if (job is null)
            return null;

        var batch = (await db.One("""
            WITH recipients AS (
                SELECT f.user_id FROM follows f JOIN users u ON u.id=f.user_id
                WHERE f.seller_id=$1 AND f.user_id>$2 AND u.status='active' AND
                    CASE WHEN $3::boolean THEN u.notify_schedule_reminders ELSE u.notify_followed_listings END
                ORDER BY f.user_id LIMIT $4
            ), written AS (
                INSERT INTO notifications(user_id,type,message)
                SELECT user_id,$5,$6 FROM recipients RETURNING user_id
            )
            SELECT count(*) AS count,max(user_id) AS last_user_id FROM written
            """, job.Int("seller_id"), job.Int("last_user_id"), job.True("schedule"),
            NotificationBatchSize, job["type"], job["message"]))!;
        var count = batch.Int("count");
        if (count < NotificationBatchSize)
            await db.Execute("DELETE FROM follower_notification_jobs WHERE id=$1", job["id"]);
        else
            await db.Execute("UPDATE follower_notification_jobs SET last_user_id=$2 WHERE id=$1", job["id"], batch.Int("last_user_id"));
        return count;
    }, cancellationToken);

    public Task<int> SendReminders(CancellationToken cancellationToken) => Run(0, "service", async db =>
    {
        var result = await db.One("""
            WITH due AS (
                SELECT sc.id, f.user_id, sc.sell_date, s.business_name, a.name AS area
                FROM public_schedules sc JOIN public_seller_profiles s ON s.id=sc.seller_id
                JOIN follows f ON f.seller_id=s.id JOIN users u ON u.id=f.user_id
                JOIN selling_areas a ON a.id=sc.area_id
                WHERE sc.sell_date=CURRENT_DATE AND sc.end_time>LOCALTIME
                  AND sc.status IN ('scheduled','available','temporarily_unavailable')
                  AND u.status='active' AND u.notify_schedule_reminders
                  AND NOT EXISTS (SELECT 1 FROM schedule_reminders_sent n WHERE
                      n.schedule_id=sc.id AND n.user_id=f.user_id AND n.sell_date=sc.sell_date)
                ORDER BY sc.id,f.user_id LIMIT $1
            ), added AS (
                INSERT INTO schedule_reminders_sent(schedule_id,user_id,sell_date)
                SELECT id,user_id,sell_date FROM due ON CONFLICT DO NOTHING
                RETURNING schedule_id,user_id,sell_date
            ), written AS (
                INSERT INTO notifications(user_id,type,message)
                SELECT due.user_id,'schedule_reminder',due.business_name||' is scheduled today at '||due.area||'.'
                FROM due JOIN added ON added.schedule_id=due.id AND added.user_id=due.user_id AND added.sell_date=due.sell_date
                RETURNING id
            )
            SELECT count(*) AS count FROM written
            """, NotificationBatchSize);
        return result!.Int("count");
    }, cancellationToken);
}
