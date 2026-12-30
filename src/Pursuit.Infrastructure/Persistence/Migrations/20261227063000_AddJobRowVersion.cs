using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pursuit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJobRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL Server fills rowversion for existing rows, so no default value is needed.
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Jobs",
                type: "rowversion",
                rowVersion: true,
                nullable: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Jobs");
        }
    }
}
