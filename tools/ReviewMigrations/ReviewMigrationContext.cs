using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace Tiangge.ReviewMigrations;

public sealed class ReviewMigrationContext(DbContextOptions<ReviewMigrationContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The numbered migrations own every other column and constraint on this table.
        modelBuilder.Entity<ReviewColumns>(review =>
        {
            review.ToTable("product_reviews", "public");
            review.Property(row => row.Id).HasColumnName("id");
            review.Property(row => row.IsAnonymous).HasColumnName("is_anonymous").HasDefaultValue(false);
        });
    }

    private sealed class ReviewColumns
    {
        public int Id { get; set; }
        public bool IsAnonymous { get; set; }
    }
}

public sealed class ReviewMigrationFactory : IDesignTimeDbContextFactory<ReviewMigrationContext>
{
    public ReviewMigrationContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("TIANGGE_MIGRATION_CONNECTION");
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Set TIANGGE_MIGRATION_CONNECTION to the database owner connection.");
        if (Uri.TryCreate(connection, UriKind.Absolute, out var url) && url.Scheme is "postgres" or "postgresql")
        {
            var credentials = url.UserInfo.Split(':', 2);
            if (credentials.Length != 2 || url.Host.Contains("-pooler", StringComparison.OrdinalIgnoreCase) ||
                credentials[0] == "tiangge_app")
                throw new InvalidOperationException("Use the direct owner URL for database migrations.");
            connection = new NpgsqlConnectionStringBuilder
            {
                Host = url.Host,
                Port = url.Port < 0 ? 5432 : url.Port,
                Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
                Username = Uri.UnescapeDataString(credentials[0]),
                Password = Uri.UnescapeDataString(credentials[1]),
                SslMode = SslMode.VerifyFull,
                Timeout = 5
            }.ConnectionString;
        }

        var options = new DbContextOptionsBuilder<ReviewMigrationContext>()
            .UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("tiangge_review_migrations", "public"))
            .Options;
        return new ReviewMigrationContext(options);
    }
}
