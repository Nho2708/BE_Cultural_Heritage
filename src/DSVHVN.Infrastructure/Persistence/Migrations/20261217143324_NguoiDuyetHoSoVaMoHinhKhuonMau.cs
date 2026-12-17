using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Khuôn mẫu kiến trúc của hồ sơ dựng 3D chuyển thành mô hình Three.js trong bảng mô hình 3D, và hồ sơ ghi người duyệt. Hồ sơ đã chọn khuôn mẫu có một mô hình bản nháp
    /// cùng tham số (không tự hiện công khai), ghi công theo người lập hồ sơ. Hoàn tác trả lại hai cột khuôn mẫu từ mô hình đang gắn; mô hình đã tạo được giữ lại.
    /// </summary>
    public partial class NguoiDuyetHoSoVaMoHinhKhuonMau : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- Khuôn mẫu đã chọn thành mô hình Three.js bản nháp, gắn làm kết quả của hồ sơ ----
            migrationBuilder.Sql(Exec(
                "INSERT INTO heritage_models (heritage_id, title, file_url, file_format, scene_config_json, file_size_bytes, license_name, author, credit, status, " +
                "created_at, deleted_at, reconstruction_id) " +
                "SELECT r.heritage_id, r.title, 'threejs://' + r.template_key, 'THREEJS', c.config, DATALENGTH(CAST(c.config AS varchar(max))), N'Mô hình nhóm tự dựng', " +
                "a.name, LEFT(a.name + N' · Mô hình nhóm tự dựng · Nhóm thực hiện', 500), 'DRAFT', r.created_at, r.deleted_at, r.id " +
                "FROM reconstructions r JOIN users u ON u.id = r.created_by " +
                "CROSS APPLY (SELECT COALESCE(NULLIF(LTRIM(u.full_name), N''), N'Nhóm thực hiện') AS name) a " +
                "CROSS APPLY (SELECT JSON_MODIFY(CASE WHEN ISJSON(r.template_params) = 1 THEN r.template_params ELSE N'{}' END, '$.template', r.template_key) AS config) c " +
                "WHERE r.template_key IS NOT NULL AND r.heritage_model_id IS NULL;"));
            migrationBuilder.Sql(Exec(
                "UPDATE r SET r.heritage_model_id = m.id FROM reconstructions r JOIN heritage_models m ON m.reconstruction_id = r.id " +
                "WHERE r.template_key IS NOT NULL AND r.heritage_model_id IS NULL;"));
            // Mô hình chỉ ghi "dựng từ hồ sơ" khi hồ sơ đã xuất bản.
            migrationBuilder.Sql(Exec(
                "UPDATE m SET m.reconstruction_id = NULL FROM heritage_models m JOIN reconstructions r ON r.id = m.reconstruction_id " +
                "WHERE r.template_key IS NOT NULL AND r.status <> 'PUBLISHED';"));

            migrationBuilder.DropCheckConstraint(
                name: "CK_reconstructions_template",
                table: "reconstructions");

            migrationBuilder.DropColumn(
                name: "template_key",
                table: "reconstructions");

            migrationBuilder.DropColumn(
                name: "template_params",
                table: "reconstructions");

            migrationBuilder.AddColumn<DateTime>(
                name: "reviewed_at",
                table: "reconstructions",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "reviewed_by",
                table: "reconstructions",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_reconstructions_reviewed_by",
                table: "reconstructions",
                column: "reviewed_by");

            migrationBuilder.AddCheckConstraint(
                name: "CK_reconstructions_review",
                table: "reconstructions",
                sql: "([reviewed_by] IS NULL AND [reviewed_at] IS NULL) OR ([reviewed_by] IS NOT NULL AND [reviewed_at] IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_reconstructions_reviewed_by",
                table: "reconstructions",
                column: "reviewed_by",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_reconstructions_reviewed_by",
                table: "reconstructions");

            migrationBuilder.DropIndex(
                name: "IX_reconstructions_reviewed_by",
                table: "reconstructions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_reconstructions_review",
                table: "reconstructions");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                table: "reconstructions");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                table: "reconstructions");

            migrationBuilder.AddColumn<string>(
                name: "template_key",
                table: "reconstructions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "template_params",
                table: "reconstructions",
                type: "nvarchar(max)",
                nullable: true);

            // ---- Khuôn mẫu và tham số lấy lại từ mô hình Three.js đang gắn ----
            migrationBuilder.Sql(Exec(
                "UPDATE r SET r.template_key = JSON_VALUE(m.scene_config_json, '$.template'), r.template_params = JSON_MODIFY(m.scene_config_json, '$.template', NULL) " +
                "FROM reconstructions r JOIN heritage_models m ON m.id = r.heritage_model_id " +
                "WHERE r.method = 'FROM_TEMPLATE' AND m.file_format = 'THREEJS' AND ISJSON(m.scene_config_json) = 1;"));

            migrationBuilder.AddCheckConstraint(
                name: "CK_reconstructions_template",
                table: "reconstructions",
                sql: "([template_key] IS NULL AND [template_params] IS NULL) OR [method] = 'FROM_TEMPLATE'");
        }

        /// <summary>Chạy câu lệnh bằng <c>EXEC</c> để SQL Server chỉ đọc tên cột khi tới lượt (cột được thêm, xóa trong cùng migration).</summary>
        private static string Exec(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";
    }
}
