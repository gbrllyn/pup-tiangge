using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewMigrations.Migrations
{
    /// <inheritdoc />
    public partial class AddAnonymousProductReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_anonymous",
                schema: "public",
                table: "product_reviews",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_anonymous",
                schema: "public",
                table: "product_reviews");
        }
    }
}
