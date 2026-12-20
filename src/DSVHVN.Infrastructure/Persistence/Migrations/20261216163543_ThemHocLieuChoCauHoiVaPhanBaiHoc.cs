using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Học liệu cho câu hỏi và phần bài học theo góp ý của hội đồng: ảnh, âm thanh, video, mô hình 3D. Thêm learning_resources (trường sở hữu hoặc NULL là học liệu chung,
    /// loại, đúng một nguồn trong media của di sản hay sự kiện, mô hình 3D của di sản, tệp tải lên; tiêu đề, chữ thay thế, ghi công, đoạn phát, góc nhìn 3D, người tạo,
    /// xóa mềm), question_resources (tối đa 3 học liệu một câu, theo thứ tự) và lesson_section_resources (tối đa 3 học liệu một phần, xóa phần thì xóa dòng nối).
    /// Không chuyển dữ liệu: ảnh cũ của câu hỏi (questions.image_url, answers.image_url) và của phần bài học giữ nguyên cách dùng cũ.
    /// Down xóa ba bảng mới (học liệu đã tạo mất theo; tệp đã tải lên vẫn nằm trong kho tệp).
    /// </summary>
    public partial class ThemHocLieuChoCauHoiVaPhanBaiHoc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "learning_resources",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    organization_id = table.Column<long>(type: "bigint", nullable: true),
                    resource_type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    media_id = table.Column<long>(type: "bigint", nullable: true),
                    heritage_model_id = table.Column<long>(type: "bigint", nullable: true),
                    file_url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    alt_text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    credit = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    start_second = table.Column<int>(type: "int", nullable: true),
                    end_second = table.Column<int>(type: "int", nullable: true),
                    camera_orbit = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_learning_resources", x => x.id);
                    table.CheckConstraint("CK_learning_resources_alt_text", "[resource_type] NOT IN ('IMAGE', 'MODEL_3D') OR [alt_text] IS NOT NULL");
                    table.CheckConstraint("CK_learning_resources_camera_orbit", "[camera_orbit] IS NULL OR [resource_type] = 'MODEL_3D'");
                    table.CheckConstraint("CK_learning_resources_clip", "([start_second] IS NULL AND [end_second] IS NULL) OR ([resource_type] IN ('AUDIO', 'VIDEO') AND ([start_second] IS NULL OR [start_second] >= 0) AND ([end_second] IS NULL OR [end_second] > 0) AND ([start_second] IS NULL OR [end_second] IS NULL OR [start_second] < [end_second]))");
                    table.CheckConstraint("CK_learning_resources_model_source", "([resource_type] = 'MODEL_3D' AND [heritage_model_id] IS NOT NULL) OR ([resource_type] <> 'MODEL_3D' AND [heritage_model_id] IS NULL)");
                    table.CheckConstraint("CK_learning_resources_one_source", "(CASE WHEN [media_id] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [heritage_model_id] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [file_url] IS NULL THEN 0 ELSE 1 END) = 1");
                    table.CheckConstraint("CK_learning_resources_resource_type", "[resource_type] IN ('IMAGE', 'AUDIO', 'VIDEO', 'MODEL_3D')");
                    table.ForeignKey(
                        name: "fk_learning_resources_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_learning_resources_heritage_model_id",
                        column: x => x.heritage_model_id,
                        principalTable: "heritage_models",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_learning_resources_media_id",
                        column: x => x.media_id,
                        principalTable: "media",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_learning_resources_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lesson_section_resources",
                columns: table => new
                {
                    section_id = table.Column<long>(type: "bigint", nullable: false),
                    resource_id = table.Column<long>(type: "bigint", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lesson_section_resources", x => new { x.section_id, x.resource_id });
                    table.CheckConstraint("CK_lesson_section_resources_sort_order", "[sort_order] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "fk_lesson_section_resources_resource_id",
                        column: x => x.resource_id,
                        principalTable: "learning_resources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lesson_section_resources_section_id",
                        column: x => x.section_id,
                        principalTable: "lesson_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "question_resources",
                columns: table => new
                {
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    resource_id = table.Column<long>(type: "bigint", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_question_resources", x => new { x.question_id, x.resource_id });
                    table.CheckConstraint("CK_question_resources_sort_order", "[sort_order] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "fk_question_resources_question_id",
                        column: x => x.question_id,
                        principalTable: "questions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_question_resources_resource_id",
                        column: x => x.resource_id,
                        principalTable: "learning_resources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_learning_resources_created_by",
                table: "learning_resources",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_learning_resources_heritage_model_id",
                table: "learning_resources",
                column: "heritage_model_id");

            migrationBuilder.CreateIndex(
                name: "IX_learning_resources_media_id",
                table: "learning_resources",
                column: "media_id");

            migrationBuilder.CreateIndex(
                name: "IX_learning_resources_organization",
                table: "learning_resources",
                columns: new[] { "organization_id", "deleted_at" });

            migrationBuilder.CreateIndex(
                name: "IX_lesson_section_resources_resource_id",
                table: "lesson_section_resources",
                column: "resource_id");

            migrationBuilder.CreateIndex(
                name: "UX_lesson_section_resources_section_sort_order",
                table: "lesson_section_resources",
                columns: new[] { "section_id", "sort_order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_question_resources_resource_id",
                table: "question_resources",
                column: "resource_id");

            migrationBuilder.CreateIndex(
                name: "UX_question_resources_question_sort_order",
                table: "question_resources",
                columns: new[] { "question_id", "sort_order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lesson_section_resources");

            migrationBuilder.DropTable(
                name: "question_resources");

            migrationBuilder.DropTable(
                name: "learning_resources");
        }
    }
}
