using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatCraft.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261130135158_mvp_foundation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "automation_rules",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                current_revision = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_automation_rules", x => x.id);
                table.UniqueConstraint("ak_automation_rules_account_id_id", x => new { x.account_id, x.id });
                table.ForeignKey(
                    name: "fk_automation_rules_instagram_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "instagram_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "contacts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                igsid = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                first_seen_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_interaction_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_contacts", x => x.id);
                table.UniqueConstraint("ak_contacts_account_id_id", x => new { x.account_id, x.id });
                table.ForeignKey(
                    name: "fk_contacts_instagram_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "instagram_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "oauth_states",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                state_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                session_id_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                consumed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_oauth_states", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "automation_revisions",
            columns: table => new
            {
                rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                initial_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                initial_button_text = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                requires_follow = table.Column<bool>(type: "boolean", nullable: false),
                follow_prompt = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                delivery_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                destination_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                reminder_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                reminder_delay_minutes = table.Column<int>(type: "integer", nullable: false),
                keywords = table.Column<string[]>(type: "text[]", nullable: false),
                media_ids = table.Column<string[]>(type: "text[]", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_automation_revisions", x => new { x.account_id, x.rule_id, x.revision });
                table.ForeignKey(
                    name: "fk_automation_revisions_automation_rules_account_id_rule_id",
                    columns: x => new { x.account_id, x.rule_id },
                    principalTable: "automation_rules",
                    principalColumns: new[] { "account_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "deliveries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                rule_revision = table.Column<int>(type: "integer", nullable: false),
                comment_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                media_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                contact_id = table.Column<Guid>(type: "uuid", nullable: true),
                status = table.Column<short>(type: "smallint", nullable: false),
                comment_created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                interaction_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                material_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                first_opened_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reminder_decision_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_deliveries", x => x.id);
                table.ForeignKey(
                    name: "fk_deliveries_automation_revisions_account_id_rule_id_rule_rev",
                    columns: x => new { x.account_id, x.rule_id, x.rule_revision },
                    principalTable: "automation_revisions",
                    principalColumns: new[] { "account_id", "rule_id", "revision" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_deliveries_contacts_account_id_contact_id",
                    columns: x => new { x.account_id, x.contact_id },
                    principalTable: "contacts",
                    principalColumns: new[] { "account_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_deliveries_instagram_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "instagram_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "tracked_links",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                encrypted_token = table.Column<byte[]>(type: "bytea", nullable: false),
                destination_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tracked_links", x => x.id);
                table.ForeignKey(
                    name: "fk_tracked_links_deliveries_delivery_id",
                    column: x => x.delivery_id,
                    principalTable: "deliveries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "link_opens",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tracked_link_id = table.Column<Guid>(type: "uuid", nullable: false),
                opened_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                client_class = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_link_opens", x => x.id);
                table.ForeignKey(
                    name: "fk_link_opens_tracked_links_tracked_link_id",
                    column: x => x.tracked_link_id,
                    principalTable: "tracked_links",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_queue_jobs_account_id_action_key",
            table: "queue_jobs",
            columns: new[] { "account_id", "action_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_queue_jobs_status_due_at_utc",
            table: "queue_jobs",
            columns: new[] { "status", "due_at_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_contacts_account_id_igsid",
            table: "contacts",
            columns: new[] { "account_id", "igsid" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_deliveries_account_id_comment_id",
            table: "deliveries",
            columns: new[] { "account_id", "comment_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_deliveries_account_id_contact_id",
            table: "deliveries",
            columns: new[] { "account_id", "contact_id" });

        migrationBuilder.CreateIndex(
            name: "ix_deliveries_account_id_rule_id_rule_revision",
            table: "deliveries",
            columns: new[] { "account_id", "rule_id", "rule_revision" });

        migrationBuilder.CreateIndex(
            name: "ix_deliveries_account_id_status",
            table: "deliveries",
            columns: new[] { "account_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_link_opens_tracked_link_id",
            table: "link_opens",
            column: "tracked_link_id");

        migrationBuilder.CreateIndex(
            name: "ix_oauth_states_state_hash",
            table: "oauth_states",
            column: "state_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_tracked_links_delivery_id",
            table: "tracked_links",
            column: "delivery_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_tracked_links_token_hash",
            table: "tracked_links",
            column: "token_hash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "link_opens");

        migrationBuilder.DropTable(
            name: "oauth_states");

        migrationBuilder.DropTable(
            name: "tracked_links");

        migrationBuilder.DropTable(
            name: "deliveries");

        migrationBuilder.DropTable(
            name: "automation_revisions");

        migrationBuilder.DropTable(
            name: "contacts");

        migrationBuilder.DropTable(
            name: "automation_rules");

        migrationBuilder.DropIndex(
            name: "ix_queue_jobs_account_id_action_key",
            table: "queue_jobs");

        migrationBuilder.DropIndex(
            name: "ix_queue_jobs_status_due_at_utc",
            table: "queue_jobs");
    }
}
