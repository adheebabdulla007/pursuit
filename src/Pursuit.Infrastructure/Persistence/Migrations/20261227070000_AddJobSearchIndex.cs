using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pursuit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJobSearchIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Jobs_IsActive_CreatedAt_Id",
                table: "Jobs",
                columns: new[] { "IsActive", "CreatedAt", "Id" },
                descending: new[] { false, true, true })
                .Annotation("SqlServer:Include", new[] { "TenantId", "Title", "Location", "JobType" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Jobs_IsActive_CreatedAt_Id",
                table: "Jobs");
        }
    }
}
