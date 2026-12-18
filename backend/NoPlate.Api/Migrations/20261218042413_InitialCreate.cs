using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NoPlate.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "activity_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    item = table.Column<string>(type: "text", nullable: false),
                    ip_address = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activity_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "gates",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    location = table.Column<string>(type: "text", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "system_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    ocr_confidence_threshold = table.Column<int>(type: "integer", nullable: false),
                    repeat_window_seconds = table.Column<int>(type: "integer", nullable: false),
                    long_stay_hours = table.Column<int>(type: "integer", nullable: false),
                    photo_retention_days = table.Column<int>(type: "integer", nullable: false),
                    time_format = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_system_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    username = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_login_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_images",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    data = table.Column<byte[]>(type: "bytea", nullable: false),
                    content_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: true),
                    height = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_images", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "cameras",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    gate_id = table.Column<string>(type: "character varying(20)", nullable: false),
                    direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ip_address = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    conn_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    confidence_threshold = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: false),
                    stream_url = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cameras", x => x.id);
                    table.ForeignKey(
                        name: "fk_cameras_gates_gate_id",
                        column: x => x.gate_id,
                        principalTable: "gates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    plate_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    plate_normalized = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    vehicle_style = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    left_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    duration_minutes = table.Column<int>(type: "integer", nullable: true),
                    entry_gate_id = table.Column<string>(type: "text", nullable: true),
                    entry_gate_name = table.Column<string>(type: "text", nullable: false),
                    entry_camera_id = table.Column<string>(type: "text", nullable: true),
                    entry_camera_name = table.Column<string>(type: "text", nullable: false),
                    exit_gate_id = table.Column<string>(type: "text", nullable: true),
                    exit_gate_name = table.Column<string>(type: "text", nullable: false),
                    exit_camera_id = table.Column<string>(type: "text", nullable: true),
                    exit_camera_name = table.Column<string>(type: "text", nullable: false),
                    entry_image_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exit_image_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_manual = table.Column<bool>(type: "boolean", nullable: false),
                    added_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    notes = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_vehicle_sessions_vehicle_images_entry_image_id",
                        column: x => x.entry_image_id,
                        principalTable: "vehicle_images",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_vehicle_sessions_vehicle_images_exit_image_id",
                        column: x => x.exit_image_id,
                        principalTable: "vehicle_images",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "scan_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    captured_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    camera_id = table.Column<string>(type: "character varying(40)", nullable: true),
                    gate_id = table.Column<string>(type: "text", nullable: true),
                    gate_name = table.Column<string>(type: "text", nullable: false),
                    camera_name = table.Column<string>(type: "text", nullable: false),
                    direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    plate_raw = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    plate_normalized = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    confidence = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    vehicle_style = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    image_id = table.Column<Guid>(type: "uuid", nullable: true),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    review_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    resolved_plate = table.Column<string>(type: "text", nullable: true),
                    resolved_by = table.Column<string>(type: "text", nullable: true),
                    resolved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    dismissed_by = table.Column<string>(type: "text", nullable: true),
                    session_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scan_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_scan_events_cameras_camera_id",
                        column: x => x.camera_id,
                        principalTable: "cameras",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_scan_events_vehicle_images_image_id",
                        column: x => x.image_id,
                        principalTable: "vehicle_images",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_at",
                table: "activity_logs",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_cameras_gate_id_direction",
                table: "cameras",
                columns: new[] { "gate_id", "direction" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cameras_ip_address",
                table: "cameras",
                column: "ip_address");

            migrationBuilder.CreateIndex(
                name: "ix_gates_name",
                table: "gates",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_camera_id",
                table: "scan_events",
                column: "camera_id");

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_captured_at",
                table: "scan_events",
                column: "captured_at");

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_gate_id_captured_at",
                table: "scan_events",
                columns: new[] { "gate_id", "captured_at" });

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_image_id",
                table: "scan_events",
                column: "image_id");

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_plate_normalized_direction_captured_at",
                table: "scan_events",
                columns: new[] { "plate_normalized", "direction", "captured_at" });

            migrationBuilder.CreateIndex(
                name: "ix_scan_events_review_status_captured_at",
                table: "scan_events",
                columns: new[] { "review_status", "captured_at" },
                filter: "state = 'Unrecognized'");

            migrationBuilder.CreateIndex(
                name: "ix_users_username",
                table: "users",
                column: "username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_images_created_at",
                table: "vehicle_images",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_sessions_entered_at",
                table: "vehicle_sessions",
                column: "entered_at");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_sessions_entry_gate_id",
                table: "vehicle_sessions",
                column: "entry_gate_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_sessions_entry_image_id",
                table: "vehicle_sessions",
                column: "entry_image_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_sessions_exit_image_id",
                table: "vehicle_sessions",
                column: "exit_image_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_sessions_left_at",
                table: "vehicle_sessions",
                column: "left_at");

            migrationBuilder.CreateIndex(
                name: "ux_sessions_plate_inside",
                table: "vehicle_sessions",
                column: "plate_normalized",
                unique: true,
                filter: "status = 'StillInside'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activity_logs");

            migrationBuilder.DropTable(
                name: "scan_events");

            migrationBuilder.DropTable(
                name: "system_settings");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "vehicle_sessions");

            migrationBuilder.DropTable(
                name: "cameras");

            migrationBuilder.DropTable(
                name: "vehicle_images");

            migrationBuilder.DropTable(
                name: "gates");
        }
    }
}
