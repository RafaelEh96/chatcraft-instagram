using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatCraft.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261219135251_company_memberships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "companies",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_companies", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "panel_users",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                normalized_username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                password_hash = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_panel_users", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "company_invites",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                company_id = table.Column<Guid>(type: "uuid", nullable: false),
                token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_company_invites", x => x.id);
                table.ForeignKey(
                    name: "fk_company_invites_companies_company_id",
                    column: x => x.company_id,
                    principalTable: "companies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "company_members",
            columns: table => new
            {
                company_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                is_admin = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_company_members", x => new { x.company_id, x.user_id });
                table.ForeignKey(
                    name: "fk_company_members_companies_company_id",
                    column: x => x.company_id,
                    principalTable: "companies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_company_members_panel_users_user_id",
                    column: x => x.user_id,
                    principalTable: "panel_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "companies",
            columns: new[] { "id", "name" },
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000001"), "Empresa principal" });

        // Only pre-existing accounts inherit the legacy company. Future inserts must supply a company.
        migrationBuilder.AddColumn<Guid>(
            name: "company_id",
            table: "instagram_accounts",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000001"));

        migrationBuilder.AlterColumn<Guid>(
            name: "company_id",
            table: "instagram_accounts",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldDefaultValue: new Guid("00000000-0000-0000-0000-000000000001"));

        migrationBuilder.CreateIndex(
            name: "ix_instagram_accounts_company_id",
            table: "instagram_accounts",
            column: "company_id");

        migrationBuilder.CreateIndex(
            name: "ix_company_invites_company_id",
            table: "company_invites",
            column: "company_id");

        migrationBuilder.CreateIndex(
            name: "ix_company_invites_token_hash",
            table: "company_invites",
            column: "token_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_company_members_user_id",
            table: "company_members",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_panel_users_normalized_username",
            table: "panel_users",
            column: "normalized_username",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "fk_instagram_accounts_companies_company_id",
            table: "instagram_accounts",
            column: "company_id",
            principalTable: "companies",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM companies WHERE id <> '00000000-0000-0000-0000-000000000001')
                   OR EXISTS (SELECT 1 FROM panel_users WHERE normalized_username <> ':operator') THEN
                    RAISE EXCEPTION 'Downgrade bloqueado para preservar usuários e isolamento entre empresas.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "fk_instagram_accounts_companies_company_id",
            table: "instagram_accounts");

        migrationBuilder.DropTable(
            name: "company_invites");

        migrationBuilder.DropTable(
            name: "company_members");

        migrationBuilder.DropTable(
            name: "companies");

        migrationBuilder.DropTable(
            name: "panel_users");

        migrationBuilder.DropIndex(
            name: "ix_instagram_accounts_company_id",
            table: "instagram_accounts");

        migrationBuilder.DropColumn(
            name: "company_id",
            table: "instagram_accounts");
    }
}
