using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatCraft.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261130143818_interaction_acceptance_time : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "initial_message_accepted_at_utc",
            table: "deliveries",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "initial_message_accepted_at_utc",
            table: "deliveries");
    }
}
