using Tiangge.Data;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public Row? GoogleAccount(string subject) => Run(0, "guest", db => db.One("""
        SELECT id,first_name,role,status,session_version FROM users WHERE google_subject=$1
        """, subject));

    public bool AccountEmailExists(string email) => Run(0, "guest", db =>
        Exists(db, "SELECT id FROM users WHERE lower(email)=$1", Email(email)));

    public Row RegisterGoogle(string subject, string email, string firstName, string lastName)
    {
        try
        {
            return Run(0, "guest", db => db.One("""
                INSERT INTO users(first_name,last_name,email,password_hash,accepted_terms_at,google_subject)
                VALUES($1,$2,$3,'',now(),$4) RETURNING id,first_name,role,session_version
                """, firstName, lastName, Email(email), subject)!);
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("This Google account or email is already in use. Log in to continue.");
        }
    }

    public void ConnectGoogle(int id, string subject, string email)
    {
        try
        {
            As(id, db =>
            {
                Need(Exists(db, """
                    UPDATE users SET google_subject=$2
                    WHERE id=$1 AND status='active' AND role<>'admin' AND lower(email)=$3
                      AND (google_subject IS NULL OR google_subject=$2)
                    RETURNING id
                    """, id, subject, Email(email)), "Use the Google account with the same email as your Tiangge account.");
                return true;
            });
        }
        catch (DatabaseException error) when (error.Code == "23505")
        {
            throw new RuleException("This Google account is already connected to another Tiangge account.");
        }
    }
}
