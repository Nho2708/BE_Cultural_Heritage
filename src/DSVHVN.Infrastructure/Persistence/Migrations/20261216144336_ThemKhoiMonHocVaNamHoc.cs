using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Thêm danh mục khối (grades, khóa chính là số khối 1-12), môn học (subjects), môn của khối (grade_subjects) và năm học của trường (school_years).
    /// Chuyển dữ liệu cũ trên CSDL đang chạy:
    /// - Lớp: mỗi cặp (trường, chuỗi năm học cũ) thành một năm học đang mở, ngày 05/09 năm đầu đến 31/05 năm sau; chuỗi trống hoặc sai dạng lấy năm học
    ///   chứa ngày tạo lớp. Cột classes.school_year_id trỏ tới năm học đó rồi bỏ cột chuỗi classes.school_year; classes.grade thành khóa ngoại tới grades.
    /// - Chủ đề chương trình: môn chưa có trong danh mục (theo tên, không phân biệt hoa thường và dấu) được thêm, cặp (khối, môn) chưa có được thêm vào
    ///   grade_subjects, curriculum_topics.grade_subject_id trỏ tới cặp đó, rồi bỏ hai cột subject, grade; khóa không trùng đổi thành
    ///   (grade_subject_id, group_title, title).
    /// Câu lệnh dữ liệu bọc EXEC(N'...') để chạy ở lô riêng trong tệp migrations.sql dạng idempotent. Down trả lại hai cột cũ của chủ đề, cột năm học
    /// dạng chuỗi của lớp cùng dữ liệu rồi xóa bốn bảng mới.
    /// </summary>
    public partial class ThemKhoiMonHocVaNamHoc : Migration
    {
        // Tên năm học hợp lệ: YYYY-YYYY, năm sau = năm trước + 1. CASE lồng nhau để chỉ đổi sang số khi chuỗi đúng mẫu.
        private const string ValidSchoolYear =
            "CASE WHEN c.school_year LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9]' THEN CASE WHEN CAST(SUBSTRING(c.school_year, 6, 4) AS int) = " +
            "CAST(SUBSTRING(c.school_year, 1, 4) AS int) + 1 AND CAST(SUBSTRING(c.school_year, 1, 4) AS int) >= 1 THEN 1 ELSE 0 END ELSE 0 END = 1";

        /// <summary>Bọc câu lệnh trong EXEC(N'...') (nhân đôi dấu nháy đơn) để câu lệnh được biên dịch ở lô riêng.</summary>
        private static string Exec(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "grades",
                columns: table => new
                {
                    id = table.Column<byte>(type: "tinyint", nullable: false),
                    name = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    school_level = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grades", x => x.id);
                    table.CheckConstraint("CK_grades_id", "[id] BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_grades_school_level", "[school_level] BETWEEN 1 AND 3");
                });

            migrationBuilder.CreateTable(
                name: "school_years",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    organization_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_school_years", x => x.id);
                    table.CheckConstraint("CK_school_years_dates", "[end_date] > [start_date]");
                    table.CheckConstraint("CK_school_years_name", "CASE WHEN [name] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9]' THEN CASE WHEN CAST(SUBSTRING([name], 6, 4) AS int) = CAST(SUBSTRING([name], 1, 4) AS int) + 1 THEN 1 ELSE 0 END ELSE 0 END = 1");
                    table.CheckConstraint("CK_school_years_status", "[status] IN ('ACTIVE', 'CLOSED')");
                    table.ForeignKey(
                        name: "fk_school_years_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "subjects",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false, defaultValueSql: "1"),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subjects", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "grade_subjects",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    grade_id = table.Column<byte>(type: "tinyint", nullable: false),
                    subject_id = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grade_subjects", x => x.id);
                    table.ForeignKey(
                        name: "fk_grade_subjects_grade_id",
                        column: x => x.grade_id,
                        principalTable: "grades",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grade_subjects_subject_id",
                        column: x => x.subject_id,
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "grades",
                columns: new[] { "id", "name", "school_level" },
                values: new object[,]
                {
                    { (byte)1, "Khối 1", (byte)1 },
                    { (byte)2, "Khối 2", (byte)1 },
                    { (byte)3, "Khối 3", (byte)1 },
                    { (byte)4, "Khối 4", (byte)1 },
                    { (byte)5, "Khối 5", (byte)1 },
                    { (byte)6, "Khối 6", (byte)2 },
                    { (byte)7, "Khối 7", (byte)2 },
                    { (byte)8, "Khối 8", (byte)2 },
                    { (byte)9, "Khối 9", (byte)2 },
                    { (byte)10, "Khối 10", (byte)3 },
                    { (byte)11, "Khối 11", (byte)3 },
                    { (byte)12, "Khối 12", (byte)3 }
                });

            migrationBuilder.InsertData(
                table: "subjects",
                columns: new[] { "id", "created_at", "is_active", "name", "sort_order", "updated_at" },
                values: new object[,]
                {
                    { 1, null, true, "Tự nhiên và Xã hội", 10, null },
                    { 2, null, true, "Lịch sử và Địa lí", 20, null },
                    { 3, null, true, "Lịch sử", 30, null }
                });

            migrationBuilder.InsertData(
                table: "grade_subjects",
                columns: new[] { "id", "grade_id", "is_active", "subject_id" },
                values: new object[,]
                {
                    { 1, (byte)1, true, 1 },
                    { 2, (byte)2, true, 1 },
                    { 3, (byte)3, true, 1 },
                    { 4, (byte)4, true, 2 },
                    { 5, (byte)5, true, 2 },
                    { 6, (byte)6, true, 2 },
                    { 7, (byte)7, true, 2 },
                    { 8, (byte)8, true, 2 },
                    { 9, (byte)9, true, 2 },
                    { 10, (byte)10, true, 3 },
                    { 11, (byte)11, true, 3 },
                    { 12, (byte)12, true, 3 }
                });

            // Cột mới tạm cho NULL; điền xong dữ liệu mới đổi thành NOT NULL.
            migrationBuilder.AddColumn<long>(
                name: "school_year_id",
                table: "classes",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "grade_subject_id",
                table: "curriculum_topics",
                type: "int",
                nullable: true);

            // Năm học của lớp: bỏ khoảng trắng thừa; chuỗi trống hoặc sai dạng thì lấy năm học chứa ngày tạo lớp (từ tháng 8 thuộc năm học mới).
            migrationBuilder.Sql(Exec("UPDATE classes SET school_year = LTRIM(RTRIM(school_year)) WHERE school_year IS NOT NULL;"));
            migrationBuilder.Sql(Exec(
                "UPDATE c SET school_year = CONCAT(y.first_year, '-', y.first_year + 1) " +
                "FROM classes c " +
                "CROSS APPLY (SELECT COALESCE(c.created_at, SYSUTCDATETIME()) AS d) t " +
                "CROSS APPLY (SELECT YEAR(t.d) - CASE WHEN MONTH(t.d) >= 8 THEN 0 ELSE 1 END AS first_year) y " +
                "WHERE c.school_year IS NULL OR NOT (" + ValidSchoolYear + ");"));

            // Mỗi cặp (trường, năm học) một năm học đang mở, 05/09 năm đầu đến 31/05 năm sau; lớp trỏ tới năm học của mình.
            migrationBuilder.Sql(Exec(
                "INSERT INTO school_years (organization_id, name, start_date, end_date, status, created_at) " +
                "SELECT x.organization_id, x.school_year, DATEFROMPARTS(CAST(LEFT(x.school_year, 4) AS int), 9, 5), " +
                "DATEFROMPARTS(CAST(LEFT(x.school_year, 4) AS int) + 1, 5, 31), 'ACTIVE', SYSUTCDATETIME() " +
                "FROM (SELECT DISTINCT organization_id, school_year FROM classes) x;"));
            migrationBuilder.Sql(Exec(
                "UPDATE c SET school_year_id = sy.id FROM classes c " +
                "JOIN school_years sy ON sy.organization_id = c.organization_id AND sy.name = c.school_year;"));

            // Môn của chủ đề: tên bỏ khoảng trắng thừa, tên trống lấy môn mặc định của khối; môn chưa có trong danh mục thì thêm (xếp sau môn nạp sẵn),
            // cặp (khối, môn) chưa có thì thêm vào môn của khối, rồi chủ đề trỏ tới cặp đó.
            migrationBuilder.Sql(Exec("UPDATE curriculum_topics SET subject = LTRIM(RTRIM(subject));"));
            migrationBuilder.Sql(Exec(
                "UPDATE curriculum_topics SET subject = CASE WHEN grade <= 3 THEN N'Tự nhiên và Xã hội' WHEN grade <= 9 THEN N'Lịch sử và Địa lí' " +
                "ELSE N'Lịch sử' END WHERE subject = '';"));
            migrationBuilder.Sql(Exec(
                "INSERT INTO subjects (name, is_active, sort_order, created_at) " +
                "SELECT x.subject, 1, 100 + 10 * ROW_NUMBER() OVER (ORDER BY x.subject), SYSUTCDATETIME() " +
                "FROM (SELECT DISTINCT t.subject FROM curriculum_topics t WHERE NOT EXISTS (SELECT 1 FROM subjects s WHERE s.name = t.subject)) x;"));
            migrationBuilder.Sql(Exec(
                "INSERT INTO grade_subjects (grade_id, subject_id, is_active) " +
                "SELECT DISTINCT t.grade, s.id, 1 FROM curriculum_topics t JOIN subjects s ON s.name = t.subject " +
                "WHERE NOT EXISTS (SELECT 1 FROM grade_subjects gs WHERE gs.grade_id = t.grade AND gs.subject_id = s.id);"));
            migrationBuilder.Sql(Exec(
                "UPDATE t SET grade_subject_id = gs.id FROM curriculum_topics t " +
                "JOIN subjects s ON s.name = t.subject JOIN grade_subjects gs ON gs.grade_id = t.grade AND gs.subject_id = s.id;"));

            migrationBuilder.AlterColumn<long>(
                name: "school_year_id",
                table: "classes",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "grade_subject_id",
                table: "curriculum_topics",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            // Bỏ cột cũ: khóa không trùng và CHECK khối của chủ đề, hai cột môn và khối của chủ đề, cột năm học dạng chuỗi của lớp.
            migrationBuilder.DropIndex(
                name: "UX_curriculum_topics_grade_subject_group_title",
                table: "curriculum_topics");

            migrationBuilder.DropCheckConstraint(
                name: "CK_curriculum_topics_grade",
                table: "curriculum_topics");

            migrationBuilder.DropColumn(
                name: "grade",
                table: "curriculum_topics");

            migrationBuilder.DropColumn(
                name: "subject",
                table: "curriculum_topics");

            migrationBuilder.DropColumn(
                name: "school_year",
                table: "classes");

            migrationBuilder.CreateIndex(
                name: "UX_curriculum_topics_grade_subject_group_title",
                table: "curriculum_topics",
                columns: new[] { "grade_subject_id", "group_title", "title" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_classes_grade",
                table: "classes",
                column: "grade");

            migrationBuilder.CreateIndex(
                name: "IX_classes_school_year_id",
                table: "classes",
                column: "school_year_id");

            migrationBuilder.CreateIndex(
                name: "IX_grade_subjects_subject_id",
                table: "grade_subjects",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "UX_grade_subjects_grade_subject",
                table: "grade_subjects",
                columns: new[] { "grade_id", "subject_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_school_years_organization_name",
                table: "school_years",
                columns: new[] { "organization_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_subjects_name",
                table: "subjects",
                column: "name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_classes_grade",
                table: "classes",
                column: "grade",
                principalTable: "grades",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_classes_school_year_id",
                table: "classes",
                column: "school_year_id",
                principalTable: "school_years",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_curriculum_topics_grade_subject_id",
                table: "curriculum_topics",
                column: "grade_subject_id",
                principalTable: "grade_subjects",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Trả lại cột cũ (tạm cho NULL), chép dữ liệu từ bảng mới, rồi đổi NOT NULL như trước.
            migrationBuilder.AddColumn<string>(
                name: "school_year",
                table: "classes",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subject",
                table: "curriculum_topics",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "grade",
                table: "curriculum_topics",
                type: "tinyint",
                nullable: true);

            migrationBuilder.Sql(Exec("UPDATE c SET school_year = sy.name FROM classes c JOIN school_years sy ON sy.id = c.school_year_id;"));
            migrationBuilder.Sql(Exec(
                "UPDATE t SET subject = s.name, grade = gs.grade_id FROM curriculum_topics t " +
                "JOIN grade_subjects gs ON gs.id = t.grade_subject_id JOIN subjects s ON s.id = gs.subject_id;"));

            migrationBuilder.AlterColumn<string>(
                name: "subject",
                table: "curriculum_topics",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<byte>(
                name: "grade",
                table: "curriculum_topics",
                type: "tinyint",
                nullable: false,
                oldClrType: typeof(byte),
                oldType: "tinyint",
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "fk_classes_grade",
                table: "classes");

            migrationBuilder.DropForeignKey(
                name: "fk_classes_school_year_id",
                table: "classes");

            migrationBuilder.DropForeignKey(
                name: "fk_curriculum_topics_grade_subject_id",
                table: "curriculum_topics");

            migrationBuilder.DropIndex(
                name: "UX_curriculum_topics_grade_subject_group_title",
                table: "curriculum_topics");

            migrationBuilder.DropIndex(
                name: "IX_classes_grade",
                table: "classes");

            migrationBuilder.DropIndex(
                name: "IX_classes_school_year_id",
                table: "classes");

            migrationBuilder.DropColumn(
                name: "grade_subject_id",
                table: "curriculum_topics");

            migrationBuilder.DropColumn(
                name: "school_year_id",
                table: "classes");

            migrationBuilder.CreateIndex(
                name: "UX_curriculum_topics_grade_subject_group_title",
                table: "curriculum_topics",
                columns: new[] { "grade", "subject", "group_title", "title" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_curriculum_topics_grade",
                table: "curriculum_topics",
                sql: "[grade] BETWEEN 6 AND 12");

            migrationBuilder.DropTable(
                name: "grade_subjects");

            migrationBuilder.DropTable(
                name: "school_years");

            migrationBuilder.DropTable(
                name: "grades");

            migrationBuilder.DropTable(
                name: "subjects");
        }
    }
}
