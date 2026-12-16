using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ThamDinhSuKienVaHoSoDung3D : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "reconstruction_id",
                table: "heritage_models",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "event_verifications",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    event_id = table.Column<long>(type: "bigint", nullable: false),
                    reviewer_name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    recorded_by = table.Column<long>(type: "bigint", nullable: false),
                    result = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    verified_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_event_verifications", x => x.id);
                    table.CheckConstraint("CK_event_verifications_result", "[result] IN ('CONFIRMED', 'REJECTED', 'NEEDS_MORE_SOURCES')");
                    table.ForeignKey(
                        name: "fk_event_verifications_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_event_verifications_recorded_by",
                        column: x => x.recorded_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reconstructions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    heritage_id = table.Column<long>(type: "bigint", nullable: false),
                    title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    target_period = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    heritage_model_id = table.Column<long>(type: "bigint", nullable: true),
                    template_key = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    template_params = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    status_note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    published_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconstructions", x => x.id);
                    table.CheckConstraint("CK_reconstructions_method", "[method] IN ('FROM_PHOTOS', 'FROM_DRAWINGS', 'FROM_TEMPLATE')");
                    table.CheckConstraint("CK_reconstructions_published_at", "[status] <> 'PUBLISHED' OR [published_at] IS NOT NULL");
                    table.CheckConstraint("CK_reconstructions_status", "[status] IN ('COLLECTING', 'MODELING', 'REVIEWING', 'PUBLISHED', 'CANCELLED')");
                    table.CheckConstraint("CK_reconstructions_template", "([template_key] IS NULL AND [template_params] IS NULL) OR [method] = 'FROM_TEMPLATE'");
                    table.ForeignKey(
                        name: "fk_reconstructions_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconstructions_heritage_id",
                        column: x => x.heritage_id,
                        principalTable: "heritages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconstructions_heritage_model_id",
                        column: x => x.heritage_model_id,
                        principalTable: "heritage_models",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_verification_references",
                columns: table => new
                {
                    verification_id = table.Column<long>(type: "bigint", nullable: false),
                    reference_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_event_verification_references", x => new { x.verification_id, x.reference_id });
                    table.ForeignKey(
                        name: "fk_event_verification_references_reference_id",
                        column: x => x.reference_id,
                        principalTable: "heritage_references",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_event_verification_references_verification_id",
                        column: x => x.verification_id,
                        principalTable: "event_verifications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reconstruction_events",
                columns: table => new
                {
                    reconstruction_id = table.Column<long>(type: "bigint", nullable: false),
                    event_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconstruction_events", x => new { x.reconstruction_id, x.event_id });
                    table.ForeignKey(
                        name: "fk_reconstruction_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reconstruction_events_reconstruction_id",
                        column: x => x.reconstruction_id,
                        principalTable: "reconstructions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reconstruction_materials",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    reconstruction_id = table.Column<long>(type: "bigint", nullable: false),
                    material_type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    file_url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    source_url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    source_name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    license_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconstruction_materials", x => x.id);
                    table.CheckConstraint("CK_reconstruction_materials_material_type", "[material_type] IN ('MAP', 'DRAWING', 'PHOTO', 'TEXT')");
                    table.CheckConstraint("CK_reconstruction_materials_source", "[file_url] IS NOT NULL OR [source_url] IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_reconstruction_materials_reconstruction_id",
                        column: x => x.reconstruction_id,
                        principalTable: "reconstructions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reconstruction_steps",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    reconstruction_id = table.Column<long>(type: "bigint", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    result_image_url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    completed_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconstruction_steps", x => x.id);
                    table.CheckConstraint("CK_reconstruction_steps_completed_at", "([status] = 'DONE' AND [completed_at] IS NOT NULL) OR ([status] <> 'DONE' AND [completed_at] IS NULL)");
                    table.CheckConstraint("CK_reconstruction_steps_status", "[status] IN ('TODO', 'DOING', 'DONE')");
                    table.ForeignKey(
                        name: "fk_reconstruction_steps_reconstruction_id",
                        column: x => x.reconstruction_id,
                        principalTable: "reconstructions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_heritage_models_reconstruction",
                table: "heritage_models",
                column: "reconstruction_id",
                unique: true,
                filter: "[reconstruction_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_event_verification_references_reference_id",
                table: "event_verification_references",
                column: "reference_id");

            migrationBuilder.CreateIndex(
                name: "IX_event_verifications_event_verified_at",
                table: "event_verifications",
                columns: new[] { "event_id", "verified_at" });

            migrationBuilder.CreateIndex(
                name: "IX_event_verifications_recorded_by",
                table: "event_verifications",
                column: "recorded_by");

            migrationBuilder.CreateIndex(
                name: "IX_reconstruction_events_event_id",
                table: "reconstruction_events",
                column: "event_id");

            migrationBuilder.CreateIndex(
                name: "IX_reconstruction_materials_reconstruction_id",
                table: "reconstruction_materials",
                column: "reconstruction_id");

            migrationBuilder.CreateIndex(
                name: "UX_reconstruction_steps_reconstruction_sort_order",
                table: "reconstruction_steps",
                columns: new[] { "reconstruction_id", "sort_order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reconstructions_created_by",
                table: "reconstructions",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_reconstructions_heritage_model_id",
                table: "reconstructions",
                column: "heritage_model_id");

            migrationBuilder.CreateIndex(
                name: "IX_reconstructions_heritage_status",
                table: "reconstructions",
                columns: new[] { "heritage_id", "status" });

            migrationBuilder.AddForeignKey(
                name: "fk_heritage_models_reconstruction_id",
                table: "heritage_models",
                column: "reconstruction_id",
                principalTable: "reconstructions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_heritage_models_reconstruction_id",
                table: "heritage_models");

            migrationBuilder.DropTable(
                name: "event_verification_references");

            migrationBuilder.DropTable(
                name: "reconstruction_events");

            migrationBuilder.DropTable(
                name: "reconstruction_materials");

            migrationBuilder.DropTable(
                name: "reconstruction_steps");

            migrationBuilder.DropTable(
                name: "event_verifications");

            migrationBuilder.DropTable(
                name: "reconstructions");

            migrationBuilder.DropIndex(
                name: "UX_heritage_models_reconstruction",
                table: "heritage_models");

            migrationBuilder.DropColumn(
                name: "reconstruction_id",
                table: "heritage_models");
        }
    }
}
