using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Api.Migrations
{
    /// <inheritdoc />
    public partial class NeedsClarification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NeedsClarification",
                table: "Questions",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NeedsClarification",
                table: "Questions");
        }
    }
}
