using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddAiCopilot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false),
                    last_activity_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ai_task_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    input = table.Column<string>(type: "jsonb", nullable: true),
                    output = table.Column<string>(type: "jsonb", nullable: true),
                    success = table.Column<bool>(type: "boolean", nullable: false),
                    message = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_task_steps", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ai_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    prompt = table.Column<string>(type: "character varying(8192)", maxLength: 8192, nullable: false),
                    answer = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    proposed_action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    proposed_arguments = table.Column<string>(type: "jsonb", nullable: true),
                    action_summary = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    action_result = table.Column<string>(type: "jsonb", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    model = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    error_message = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_tasks", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ai_sessions_company_id",
                table: "ai_sessions",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_ai_sessions_company_id_public_id",
                table: "ai_sessions",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ai_sessions_user_id_last_activity_at",
                table: "ai_sessions",
                columns: new[] { "user_id", "last_activity_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_task_steps_company_id",
                table: "ai_task_steps",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_ai_task_steps_task_id_sequence",
                table: "ai_task_steps",
                columns: new[] { "task_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_tasks_company_id",
                table: "ai_tasks",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_ai_tasks_company_id_public_id",
                table: "ai_tasks",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ai_tasks_company_id_status",
                table: "ai_tasks",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_tasks_session_id_created",
                table: "ai_tasks",
                columns: new[] { "session_id", "created" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_sessions");

            migrationBuilder.DropTable(
                name: "ai_task_steps");

            migrationBuilder.DropTable(
                name: "ai_tasks");
        }
    }
}
