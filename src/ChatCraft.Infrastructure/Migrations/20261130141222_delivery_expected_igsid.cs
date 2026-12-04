using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatCraft.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261130141222_delivery_expected_igsid : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "expected_igsid",
            table: "deliveries",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "expected_igsid",
            table: "deliveries");
    }
}
