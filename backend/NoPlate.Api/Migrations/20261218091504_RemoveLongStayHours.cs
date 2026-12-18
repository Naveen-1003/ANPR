using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NoPlate.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLongStayHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "long_stay_hours",
                table: "system_settings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "long_stay_hours",
                table: "system_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
