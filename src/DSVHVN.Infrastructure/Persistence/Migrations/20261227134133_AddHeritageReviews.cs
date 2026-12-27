using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHeritageReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "content_version",
                table: "heritages",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "review_status",
                table: "heritages",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "submitted_at",
                table: "heritages",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "submitted_by",
                table: "heritages",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "heritage_reviews",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    heritage_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    decision = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    reviewed_by = table.Column<long>(type: "bigint", nullable: false),
                    reviewer_unit = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    reviewed_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_heritage_reviews", x => x.id);
                    table.CheckConstraint("CK_heritage_reviews_decision", "[decision] IN ('APPROVED', 'NEEDS_REVISION', 'REJECTED')");
                    table.CheckConstraint("CK_heritage_reviews_kind", "[kind] IN ('EXPERT', 'COPYRIGHT')");
                    table.CheckConstraint("CK_heritage_reviews_reason", "[decision] = 'APPROVED' OR [reason] IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_heritage_reviews_heritage_id",
                        column: x => x.heritage_id,
                        principalTable: "heritages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_heritage_reviews_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "heritage_teaching_approvals",
                columns: table => new
                {
                    heritage_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    level = table.Column<byte>(type: "tinyint", nullable: false),
                    approved_by = table.Column<long>(type: "bigint", nullable: true),
                    approved_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_heritage_teaching_approvals", x => new { x.heritage_id, x.version, x.level });
                    table.CheckConstraint("CK_heritage_teaching_approvals_level", "[level] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "fk_heritage_teaching_approvals_approved_by",
                        column: x => x.approved_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_heritage_teaching_approvals_heritage_id",
                        column: x => x.heritage_id,
                        principalTable: "heritages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_heritages_submitted_by",
                table: "heritages",
                column: "submitted_by");

            migrationBuilder.AddCheckConstraint(
                name: "CK_heritages_review_status",
                table: "heritages",
                sql: "[review_status] IN ('SUBMITTED', 'NEEDS_REVISION', 'REJECTED', 'VERIFIED', 'OUTDATED')");

            migrationBuilder.CreateIndex(
                name: "IX_heritage_reviews_reviewed_by",
                table: "heritage_reviews",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "UX_heritage_reviews_heritage_version_kind",
                table: "heritage_reviews",
                columns: new[] { "heritage_id", "version", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_heritage_teaching_approvals_approved_by",
                table: "heritage_teaching_approvals",
                column: "approved_by");

            migrationBuilder.AddForeignKey(
                name: "fk_heritages_submitted_by",
                table: "heritages",
                column: "submitted_by",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Di sản đã xuất bản trước khi có quy trình thẩm định vẫn dùng để dạy được ở mọi cấp (phiên bản 0, không có người cấp phép);
            // trạng thái thẩm định để trống vì chưa ai thẩm định.
            migrationBuilder.Sql("""
                INSERT INTO heritage_teaching_approvals (heritage_id, version, level, approved_by, approved_at)
                SELECT h.id, 0, l.level, NULL, SYSUTCDATETIME()
                FROM heritages h CROSS JOIN (VALUES (1), (2), (3)) AS l(level)
                WHERE h.status IN (N'PUBLISHED', N'ARCHIVED') AND h.deleted_at IS NULL
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_heritages_submitted_by",
                table: "heritages");

            migrationBuilder.DropTable(
                name: "heritage_reviews");

            migrationBuilder.DropTable(
                name: "heritage_teaching_approvals");

            migrationBuilder.DropIndex(
                name: "IX_heritages_submitted_by",
                table: "heritages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_heritages_review_status",
                table: "heritages");

            migrationBuilder.DropColumn(
                name: "content_version",
                table: "heritages");

            migrationBuilder.DropColumn(
                name: "review_status",
                table: "heritages");

            migrationBuilder.DropColumn(
                name: "submitted_at",
                table: "heritages");

            migrationBuilder.DropColumn(
                name: "submitted_by",
                table: "heritages");
        }
    }
}
