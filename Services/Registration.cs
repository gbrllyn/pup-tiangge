using Microsoft.AspNetCore.Identity;
using Npgsql;
using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed record RegistrationResult(Row? Account, string? Error = null, string? Field = null);

public sealed partial class Marketplace
{
    private const string DuplicateEmail = "An account already uses this email address.";
    private const string RegistrationLookup = """
        SELECT id,first_name,role,status,session_version,password_hash,registration_key
        FROM users WHERE normalized_email=normalize_account_email($1)
        """;

    private static bool IsDuplicateEmail(PostgresException error) =>
        error.SqlState == PostgresErrorCodes.UniqueViolation && error.ConstraintName == "users_normalized_email_key";

    public Task<RegistrationResult> Register(RegisterForm form, CancellationToken cancellationToken) =>
        Run(0, "guest", async db =>
        {
            var existing = await db.One(RegistrationLookup, form.Email);
            if (existing is not null)
                return ExistingRegistration(existing, form);

            if (form.Seller && (form.CategoryId is not int category ||
                !await Exists(db, "SELECT id FROM categories WHERE id=$1", category)))
                return new RegistrationResult(null, "Choose a primary category.", nameof(form.CategoryId));

            var account = await db.One("""
                INSERT INTO users(first_name,last_name,email,password_hash,accepted_terms_at,registration_key)
                VALUES($1,$2,$3,$4,now(),$5)
                ON CONFLICT (normalized_email) DO NOTHING
                RETURNING id,first_name,role,session_version
                """, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email),
                hasher.HashPassword("", form.Password), form.RegistrationKey);

            if (account is null)
                return ExistingRegistration(await db.One(RegistrationLookup, form.Email), form);

            if (form.Seller)
                await db.Execute("""
                    INSERT INTO seller_profiles(user_id,primary_category_id,business_name,is_public)
                    VALUES($1,$2,'',false)
                    """, account.Id, form.CategoryId);

            return new RegistrationResult(account);
        }, cancellationToken);

    private RegistrationResult ExistingRegistration(Row? existing, RegisterForm form)
    {
        if (existing is not null && existing["status"] == "active" && existing["role"] == "buyer" &&
            Guid.TryParse(existing["registration_key"], out var key) && key == form.RegistrationKey &&
            hasher.VerifyHashedPassword("", existing["password_hash"], form.Password) != PasswordVerificationResult.Failed)
            return new RegistrationResult(existing);
        return new RegistrationResult(null, DuplicateEmail, nameof(form.Email));
    }
}
