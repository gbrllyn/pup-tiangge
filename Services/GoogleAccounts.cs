using Npgsql;
using Tiangge.Data;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    private static bool IsDuplicateGoogle(PostgresException error) =>
        error.SqlState == PostgresErrorCodes.UniqueViolation && error.ConstraintName == "users_google_subject_key";

    public Task<Row?> GoogleAccount(string subject) => Run(0, "guest", async db => await db.One("""
        SELECT id,first_name,role,status,session_version FROM users WHERE google_subject=$1
        """, subject));

    public Task<bool> AccountEmailExists(string email) => Run(0, "guest", async db =>
        await Exists(db, "SELECT id FROM users WHERE normalized_email=normalize_account_email($1)", Email(email)));

    public async Task<Row> RegisterGoogle(string subject, string email, string firstName, string lastName)
    {
        try
        {
            return await Run(0, "guest", async db => (await db.One("""
                INSERT INTO users(first_name,last_name,email,password_hash,accepted_terms_at,google_subject)
                VALUES($1,$2,$3,'',now(),$4) RETURNING id,first_name,role,session_version
                """, firstName, lastName, Email(email), subject))!);
        }
        catch (PostgresException error) when (IsDuplicateEmail(error) || IsDuplicateGoogle(error))
        {
            throw new RuleException("This Google account or email is already in use. Log in to continue.");
        }
    }

    public async Task ConnectGoogle(int id, string subject, string email)
    {
        try
        {
            await As(id, async db =>
            {
                Need(await Exists(db, """
                    UPDATE users SET google_subject=$2
                    WHERE id=$1 AND status='active' AND role<>'admin' AND normalized_email=normalize_account_email($3)
                      AND (google_subject IS NULL OR google_subject=$2)
                    RETURNING id
                    """, id, subject, Email(email)), "Use the Google account with the same email as your Tiangge account.");
                return true;
            });
        }
        catch (PostgresException error) when (IsDuplicateGoogle(error))
        {
            throw new RuleException("This Google account is already connected to another Tiangge account.");
        }
    }
}
