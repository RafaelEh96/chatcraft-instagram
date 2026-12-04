using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatCraft.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261130143343_follower_recheck_count : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "follower_recheck_count",
            table: "deliveries",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "follower_recheck_count",
            table: "deliveries");
    }
}
