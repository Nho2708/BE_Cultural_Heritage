using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bài học viết một lần cho một môn của một khối rồi giao cho nhiều lớp, trong kế hoạch dạy học có thứ tự của từng năm học.
    /// Thêm kế hoạch dạy học (teaching_plans: một kế hoạch cho mỗi năm học và môn của khối), bài trong kế hoạch (planned_lessons: thứ tự, phải học xong bài trước)
    /// và bài đã giao cho lớp (assigned_lessons: mã bài học riêng của lớp, giờ mở, hạn, người giao, lúc gửi thông báo). Bài học bỏ lớp (class_id) và mã bài học
    /// (access_code), thêm trường (organization_id), môn của khối (grade_subject_id) và chủ đề chương trình tùy chọn (curriculum_topic_id); thông báo cho học sinh
    /// ghi bài đã giao cho lớp (assigned_lesson_id).
    /// Chuyển dữ liệu cũ trên CSDL đang chạy:
    /// - Bài học: trường là trường của lớp cũ; môn của khối là môn mặc định của khối của lớp (môn của khối nạp sẵn có mã bằng số khối).
    /// - Mỗi cặp (năm học của lớp, môn của khối của bài) một kế hoạch, người tạo là giáo viên của bài tạo sớm nhất. Bài vào kế hoạch theo thứ tự tạo bài,
    ///   không bật "phải học xong bài trước". Mỗi bài (kể cả bài đã xóa mềm) được giao cho lớp cũ, GIỮ NGUYÊN mã bài học cũ (bài nháp chưa có mã thì mã để trống),
    ///   lúc giao là lúc tạo bài, lúc gửi thông báo là lần gửi thông báo bài học gần nhất. Thông báo đã gửi trỏ tới bài đã giao cho lớp của em nhận.
    /// - Trạng thái thư viện bài mẫu của bài không đổi.
    /// Câu lệnh dữ liệu bọc EXEC(N'...') để chạy ở lô riêng trong tệp migrations.sql dạng idempotent.
    /// Down trả lại lớp và mã bài học của bài từ lần giao sớm nhất (các lần giao khác mất); bài chưa giao lớp nào lấy một lớp của trường, ưu tiên đúng khối.
    /// </summary>
    public partial class GiaoBaiHocChoNhieuLopTheoKeHoach : Migration
    {
        /// <summary>Bọc câu lệnh trong EXEC(N'...') (nhân đôi dấu nháy đơn) để câu lệnh được biên dịch ở lô riêng.</summary>
        private static string Exec(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_lessons_class_id",
                table: "lessons");

            migrationBuilder.AddColumn<long>(
                name: "organization_id",
                table: "lessons",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "grade_subject_id",
                table: "lessons",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "curriculum_topic_id",
                table: "lessons",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "assigned_lesson_id",
                table: "student_notifications",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "teaching_plans",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    school_year_id = table.Column<long>(type: "bigint", nullable: false),
                    grade_subject_id = table.Column<int>(type: "int", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teaching_plans", x => x.id);
                    table.ForeignKey(
                        name: "fk_teaching_plans_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_teaching_plans_grade_subject_id",
                        column: x => x.grade_subject_id,
                        principalTable: "grade_subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_teaching_plans_school_year_id",
                        column: x => x.school_year_id,
                        principalTable: "school_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "planned_lessons",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    teaching_plan_id = table.Column<long>(type: "bigint", nullable: false),
                    lesson_id = table.Column<long>(type: "bigint", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    requires_previous = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_planned_lessons", x => x.id);
                    table.ForeignKey(
                        name: "fk_planned_lessons_lesson_id",
                        column: x => x.lesson_id,
                        principalTable: "lessons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_planned_lessons_teaching_plan_id",
                        column: x => x.teaching_plan_id,
                        principalTable: "teaching_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assigned_lessons",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    planned_lesson_id = table.Column<long>(type: "bigint", nullable: false),
                    class_id = table.Column<long>(type: "bigint", nullable: false),
                    access_code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    open_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    due_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    assigned_by = table.Column<long>(type: "bigint", nullable: false),
                    assigned_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    notified_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assigned_lessons", x => x.id);
                    table.CheckConstraint("CK_assigned_lessons_due_after_open", "[due_at] IS NULL OR [open_at] IS NULL OR [due_at] > [open_at]");
                    table.ForeignKey(
                        name: "fk_assigned_lessons_assigned_by",
                        column: x => x.assigned_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assigned_lessons_class_id",
                        column: x => x.class_id,
                        principalTable: "classes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assigned_lessons_planned_lesson_id",
                        column: x => x.planned_lesson_id,
                        principalTable: "planned_lessons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Trường và môn của khối của bài lấy từ lớp cũ.
            migrationBuilder.Sql(Exec(
                "UPDATE l SET organization_id = c.organization_id, grade_subject_id = c.grade FROM lessons l JOIN classes c ON c.id = l.class_id;"));

            // Mỗi cặp (năm học của lớp, môn của khối) một kế hoạch; người tạo là giáo viên của bài tạo sớm nhất.
            migrationBuilder.Sql(Exec(
                "INSERT INTO teaching_plans (school_year_id, grade_subject_id, created_by, created_at, updated_at) " +
                "SELECT x.school_year_id, x.grade_subject_id, x.teacher_id, x.created_at, x.created_at FROM (" +
                "SELECT c.school_year_id, l.grade_subject_id, l.teacher_id, COALESCE(l.created_at, SYSUTCDATETIME()) AS created_at, " +
                "ROW_NUMBER() OVER (PARTITION BY c.school_year_id, l.grade_subject_id ORDER BY l.created_at, l.id) AS rn " +
                "FROM lessons l JOIN classes c ON c.id = l.class_id) x WHERE x.rn = 1;"));

            // Bài vào kế hoạch theo thứ tự tạo bài, không bật "phải học xong bài trước".
            migrationBuilder.Sql(Exec(
                "INSERT INTO planned_lessons (teaching_plan_id, lesson_id, sort_order, requires_previous) " +
                "SELECT tp.id, l.id, ROW_NUMBER() OVER (PARTITION BY tp.id ORDER BY l.created_at, l.id), 0 " +
                "FROM lessons l JOIN classes c ON c.id = l.class_id " +
                "JOIN teaching_plans tp ON tp.school_year_id = c.school_year_id AND tp.grade_subject_id = l.grade_subject_id;"));

            // Giao bài cho lớp cũ, giữ nguyên mã bài học cũ.
            migrationBuilder.Sql(Exec(
                "INSERT INTO assigned_lessons (planned_lesson_id, class_id, access_code, open_at, due_at, assigned_by, assigned_at, notified_at) " +
                "SELECT pl.id, l.class_id, l.access_code, NULL, NULL, l.teacher_id, COALESCE(l.created_at, SYSUTCDATETIME()), " +
                "(SELECT MAX(n.created_at) FROM student_notifications n WHERE n.lesson_id = l.id AND n.kind = 'LESSON') " +
                "FROM lessons l JOIN planned_lessons pl ON pl.lesson_id = l.id;"));

            // Thông báo đã gửi trỏ tới bài đã giao cho lớp của em nhận.
            migrationBuilder.Sql(Exec(
                "UPDATE n SET assigned_lesson_id = al.id FROM student_notifications n " +
                "JOIN students s ON s.id = n.student_id " +
                "JOIN planned_lessons pl ON pl.lesson_id = n.lesson_id " +
                "JOIN assigned_lessons al ON al.planned_lesson_id = pl.id AND al.class_id = s.class_id;"));

            migrationBuilder.AlterColumn<long>(
                name: "organization_id",
                table: "lessons",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "grade_subject_id",
                table: "lessons",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.DropIndex(
                name: "UX_lessons_access_code",
                table: "lessons");

            migrationBuilder.DropIndex(
                name: "IX_lessons_class_id",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "access_code",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "class_id",
                table: "lessons");

            migrationBuilder.CreateIndex(
                name: "IX_lessons_organization_id",
                table: "lessons",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "IX_assigned_lessons_assigned_by",
                table: "assigned_lessons",
                column: "assigned_by");

            migrationBuilder.CreateIndex(
                name: "IX_assigned_lessons_class_id",
                table: "assigned_lessons",
                column: "class_id");

            migrationBuilder.CreateIndex(
                name: "UX_assigned_lessons_access_code",
                table: "assigned_lessons",
                column: "access_code",
                unique: true,
                filter: "[access_code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_assigned_lessons_planned_lesson_class",
                table: "assigned_lessons",
                columns: new[] { "planned_lesson_id", "class_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_planned_lessons_lesson_id",
                table: "planned_lessons",
                column: "lesson_id");

            migrationBuilder.CreateIndex(
                name: "IX_planned_lessons_plan_order",
                table: "planned_lessons",
                columns: new[] { "teaching_plan_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "UX_planned_lessons_plan_lesson",
                table: "planned_lessons",
                columns: new[] { "teaching_plan_id", "lesson_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_teaching_plans_created_by",
                table: "teaching_plans",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_teaching_plans_grade_subject_id",
                table: "teaching_plans",
                column: "grade_subject_id");

            migrationBuilder.CreateIndex(
                name: "UX_teaching_plans_school_year_grade_subject",
                table: "teaching_plans",
                columns: new[] { "school_year_id", "grade_subject_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_student_notifications_assigned_lesson_id",
                table: "student_notifications",
                column: "assigned_lesson_id");

            migrationBuilder.CreateIndex(
                name: "IX_lessons_curriculum_topic_id",
                table: "lessons",
                column: "curriculum_topic_id");

            migrationBuilder.CreateIndex(
                name: "IX_lessons_grade_subject_id",
                table: "lessons",
                column: "grade_subject_id");

            migrationBuilder.AddForeignKey(
                name: "fk_lessons_curriculum_topic_id",
                table: "lessons",
                column: "curriculum_topic_id",
                principalTable: "curriculum_topics",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_lessons_grade_subject_id",
                table: "lessons",
                column: "grade_subject_id",
                principalTable: "grade_subjects",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_lessons_organization_id",
                table: "lessons",
                column: "organization_id",
                principalTable: "organizations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_student_notifications_assigned_lesson_id",
                table: "student_notifications",
                column: "assigned_lesson_id",
                principalTable: "assigned_lessons",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_lessons_curriculum_topic_id",
                table: "lessons");

            migrationBuilder.DropForeignKey(
                name: "fk_lessons_grade_subject_id",
                table: "lessons");

            migrationBuilder.DropForeignKey(
                name: "fk_lessons_organization_id",
                table: "lessons");

            migrationBuilder.DropForeignKey(
                name: "fk_student_notifications_assigned_lesson_id",
                table: "student_notifications");

            migrationBuilder.AddColumn<long>(
                name: "class_id",
                table: "lessons",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "access_code",
                table: "lessons",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            // Lớp và mã bài học từ lần giao sớm nhất của bài.
            migrationBuilder.Sql(Exec(
                "UPDATE l SET class_id = a.class_id, access_code = a.access_code FROM lessons l " +
                "CROSS APPLY (SELECT TOP 1 al.class_id, al.access_code FROM assigned_lessons al JOIN planned_lessons pl ON pl.id = al.planned_lesson_id " +
                "WHERE pl.lesson_id = l.id ORDER BY al.assigned_at, al.id) a;"));

            // Bài chưa giao lớp nào: một lớp của trường, ưu tiên đúng khối, lớp chưa xóa, lớp mới nhất.
            migrationBuilder.Sql(Exec(
                "UPDATE l SET class_id = (SELECT TOP 1 c.id FROM classes c JOIN grade_subjects gs ON gs.id = l.grade_subject_id " +
                "WHERE c.organization_id = l.organization_id " +
                "ORDER BY CASE WHEN c.grade = gs.grade_id THEN 0 ELSE 1 END, CASE WHEN c.deleted_at IS NULL THEN 0 ELSE 1 END, c.id DESC) " +
                "FROM lessons l WHERE l.class_id IS NULL;"));

            migrationBuilder.DropTable(
                name: "assigned_lessons");

            migrationBuilder.DropTable(
                name: "planned_lessons");

            migrationBuilder.DropTable(
                name: "teaching_plans");

            migrationBuilder.DropIndex(
                name: "IX_student_notifications_assigned_lesson_id",
                table: "student_notifications");

            migrationBuilder.DropIndex(
                name: "IX_lessons_curriculum_topic_id",
                table: "lessons");

            migrationBuilder.DropIndex(
                name: "IX_lessons_grade_subject_id",
                table: "lessons");

            migrationBuilder.DropIndex(
                name: "IX_lessons_organization_id",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "assigned_lesson_id",
                table: "student_notifications");

            migrationBuilder.DropColumn(
                name: "curriculum_topic_id",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "grade_subject_id",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "organization_id",
                table: "lessons");

            migrationBuilder.AlterColumn<long>(
                name: "class_id",
                table: "lessons",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_lessons_class_id",
                table: "lessons",
                column: "class_id");

            migrationBuilder.CreateIndex(
                name: "UX_lessons_access_code",
                table: "lessons",
                column: "access_code",
                unique: true,
                filter: "[access_code] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_lessons_class_id",
                table: "lessons",
                column: "class_id",
                principalTable: "classes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
