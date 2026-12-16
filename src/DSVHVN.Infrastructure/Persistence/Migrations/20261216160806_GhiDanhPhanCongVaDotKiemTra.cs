using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mô hình dữ liệu theo góp ý của hội đồng: học sinh thuộc lớp qua ghi danh, giáo viên dạy môn theo phân công, bài kiểm tra mở theo đợt của từng lớp.
    /// Thêm ghi danh (enrollments: học sinh, lớp, lúc vào, lúc rời, trạng thái đang học, đã chuyển lớp, đã học xong; mỗi em một ghi danh đang học),
    /// phân công giảng dạy (teaching_assignments: giáo viên dạy một môn của khối cho một lớp) và đợt kiểm tra (quiz_sessions: một đợt cho mỗi bài kiểm tra
    /// và mỗi lớp được giao bài học, có giờ mở, giờ đóng, mã bài kiểm tra riêng, trạng thái). Học sinh bỏ lớp (class_id), thêm trường (organization_id).
    /// Bài kiểm tra bỏ giờ mở, giờ đóng, mã. Lượt làm bài thêm đợt (quiz_session_id); mỗi em một lượt mỗi đợt thay cho mỗi em một lượt mỗi bài kiểm tra.
    /// Chuyển dữ liệu cũ trên CSDL đang chạy:
    /// - Mỗi học sinh (kể cả em đã xóa mềm) một ghi danh đang học vào lớp cũ, lúc vào là lúc tạo em; trường của em là trường của lớp cũ.
    /// - Mỗi lớp (kể cả lớp đã xóa mềm) một phân công: giáo viên của lớp (nay là giáo viên chủ nhiệm) dạy môn mặc định của khối
    ///   (môn của khối nạp sẵn có mã bằng số khối), lúc phân công là lúc tạo lớp.
    /// - Mỗi bài kiểm tra (kể cả bài đã xóa mềm) một đợt cho mỗi lớp đã được giao bài học của nó, chép giờ mở, giờ đóng; bài đã đóng thì đợt đã đóng.
    ///   Mã bài kiểm tra cũ thuộc đợt của lớp được giao bài sớm nhất (lớp cũ của bài).
    /// - Lượt làm bài thuộc đợt của lớp cũ của em; lớp đó không có đợt thì đợt sớm nhất của bài kiểm tra. Còn lượt không tìm được đợt thì dừng migration.
    /// Câu lệnh dữ liệu bọc EXEC(N'...') để chạy ở lô riêng trong tệp migrations.sql dạng idempotent.
    /// Down trả học sinh về lớp của ghi danh đang học (không có thì ghi danh mới nhất), giờ mở, giờ đóng, mã của bài kiểm tra từ đợt sớm nhất; em có lượt ở nhiều đợt
    /// của cùng một bài kiểm tra thì chỉ giữ lượt sớm nhất (các lượt sau và câu trả lời của chúng bị xóa). Phân công giảng dạy mất.
    /// </summary>
    public partial class GhiDanhPhanCongVaDotKiemTra : Migration
    {
        /// <summary>Bọc câu lệnh trong EXEC(N'...') (nhân đôi dấu nháy đơn) để câu lệnh được biên dịch ở lô riêng.</summary>
        private static string Exec(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "enrollments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    student_id = table.Column<long>(type: "bigint", nullable: false),
                    class_id = table.Column<long>(type: "bigint", nullable: false),
                    enrolled_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    left_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_enrollments", x => x.id);
                    table.CheckConstraint("CK_enrollments_left_after_enrolled", "[left_at] IS NULL OR [left_at] >= [enrolled_at]");
                    table.CheckConstraint("CK_enrollments_status", "[status] IN ('ACTIVE', 'TRANSFERRED', 'COMPLETED')");
                    table.ForeignKey(
                        name: "fk_enrollments_class_id",
                        column: x => x.class_id,
                        principalTable: "classes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_enrollments_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quiz_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    quiz_id = table.Column<long>(type: "bigint", nullable: false),
                    assigned_lesson_id = table.Column<long>(type: "bigint", nullable: false),
                    open_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    close_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    access_code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quiz_sessions", x => x.id);
                    table.CheckConstraint("CK_quiz_sessions_close_after_open", "[open_at] IS NULL OR [close_at] IS NULL OR [close_at] > [open_at]");
                    table.CheckConstraint("CK_quiz_sessions_status", "[status] IN ('ACTIVE', 'CLOSED')");
                    table.ForeignKey(
                        name: "fk_quiz_sessions_assigned_lesson_id",
                        column: x => x.assigned_lesson_id,
                        principalTable: "assigned_lessons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quiz_sessions_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "teaching_assignments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    teacher_id = table.Column<long>(type: "bigint", nullable: false),
                    class_id = table.Column<long>(type: "bigint", nullable: false),
                    grade_subject_id = table.Column<int>(type: "int", nullable: false),
                    assigned_at = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teaching_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_teaching_assignments_class_id",
                        column: x => x.class_id,
                        principalTable: "classes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_teaching_assignments_grade_subject_id",
                        column: x => x.grade_subject_id,
                        principalTable: "grade_subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_teaching_assignments_teacher_id",
                        column: x => x.teacher_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_status",
                table: "enrollments",
                columns: new[] { "class_id", "status" });

            migrationBuilder.CreateIndex(
                name: "UX_enrollments_student_active",
                table: "enrollments",
                column: "student_id",
                unique: true,
                filter: "[status] = 'ACTIVE'");

            migrationBuilder.CreateIndex(
                name: "UX_enrollments_student_class",
                table: "enrollments",
                columns: new[] { "student_id", "class_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_quiz_sessions_assigned_lesson_id",
                table: "quiz_sessions",
                column: "assigned_lesson_id");

            migrationBuilder.CreateIndex(
                name: "UX_quiz_sessions_access_code",
                table: "quiz_sessions",
                column: "access_code",
                unique: true,
                filter: "[access_code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_quiz_sessions_quiz_assigned_lesson",
                table: "quiz_sessions",
                columns: new[] { "quiz_id", "assigned_lesson_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_teaching_assignments_grade_subject_id",
                table: "teaching_assignments",
                column: "grade_subject_id");

            migrationBuilder.CreateIndex(
                name: "IX_teaching_assignments_teacher_id",
                table: "teaching_assignments",
                column: "teacher_id");

            migrationBuilder.CreateIndex(
                name: "UX_teaching_assignments_class_grade_subject",
                table: "teaching_assignments",
                columns: new[] { "class_id", "grade_subject_id" },
                unique: true);

            // ---- Ghi danh: trường của em và một ghi danh đang học vào lớp cũ ----
            migrationBuilder.AddColumn<long>(
                name: "organization_id",
                table: "students",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql(Exec(
                "UPDATE s SET s.organization_id = c.organization_id FROM students s JOIN classes c ON c.id = s.class_id;"));

            migrationBuilder.Sql(Exec(
                "INSERT INTO enrollments (student_id, class_id, enrolled_at, left_at, status) " +
                "SELECT s.id, s.class_id, COALESCE(s.created_at, SYSUTCDATETIME()), NULL, 'ACTIVE' FROM students s " +
                "WHERE NOT EXISTS (SELECT 1 FROM enrollments e WHERE e.student_id = s.id);"));

            // ---- Phân công: giáo viên chủ nhiệm dạy môn mặc định của khối ----
            migrationBuilder.Sql(Exec(
                "INSERT INTO teaching_assignments (teacher_id, class_id, grade_subject_id, assigned_at) " +
                "SELECT c.teacher_id, c.id, gs.id, COALESCE(c.created_at, SYSUTCDATETIME()) FROM classes c " +
                "JOIN grade_subjects gs ON gs.id = c.grade " +
                "WHERE NOT EXISTS (SELECT 1 FROM teaching_assignments t WHERE t.class_id = c.id AND t.grade_subject_id = gs.id);"));

            // ---- Đợt kiểm tra: một đợt cho mỗi lớp được giao bài học, chép giờ; mã cũ về lớp được giao sớm nhất ----
            migrationBuilder.Sql(Exec(
                "INSERT INTO quiz_sessions (quiz_id, assigned_lesson_id, open_at, close_at, access_code, status, created_at) " +
                "SELECT q.id, al.id, q.open_at, q.close_at, NULL, CASE WHEN q.status = 'CLOSED' THEN 'CLOSED' ELSE 'ACTIVE' END, " +
                "COALESCE(q.published_at, q.created_at, SYSUTCDATETIME()) " +
                "FROM quizzes q JOIN planned_lessons pl ON pl.lesson_id = q.lesson_id JOIN assigned_lessons al ON al.planned_lesson_id = pl.id " +
                "WHERE NOT EXISTS (SELECT 1 FROM quiz_sessions x WHERE x.quiz_id = q.id AND x.assigned_lesson_id = al.id);"));

            migrationBuilder.Sql(Exec(
                "UPDATE x SET x.access_code = q.access_code FROM quiz_sessions x JOIN quizzes q ON q.id = x.quiz_id " +
                "WHERE q.access_code IS NOT NULL AND x.id = (SELECT TOP 1 y.id FROM quiz_sessions y JOIN assigned_lessons al ON al.id = y.assigned_lesson_id " +
                "WHERE y.quiz_id = q.id ORDER BY al.assigned_at, al.id);"));

            // ---- Lượt làm bài: đợt của lớp cũ của em ----
            migrationBuilder.AddColumn<long>(
                name: "quiz_session_id",
                table: "attempts",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql(Exec(
                "UPDATE a SET a.quiz_session_id = (SELECT TOP 1 x.id FROM quiz_sessions x JOIN assigned_lessons al ON al.id = x.assigned_lesson_id " +
                "WHERE x.quiz_id = a.quiz_id ORDER BY CASE WHEN al.class_id = s.class_id THEN 0 ELSE 1 END, al.assigned_at, al.id) " +
                "FROM attempts a JOIN students s ON s.id = a.student_id WHERE a.quiz_session_id IS NULL;"));

            migrationBuilder.Sql(Exec(
                "IF EXISTS (SELECT 1 FROM attempts WHERE quiz_session_id IS NULL) " +
                "THROW 50000, 'Co luot lam bai khong tim duoc dot kiem tra: bai hoc cua bai kiem tra chua giao cho lop nao.', 1;"));

            migrationBuilder.AlterColumn<long>(
                name: "quiz_session_id",
                table: "attempts",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.DropIndex(
                name: "UX_attempts_quiz_student",
                table: "attempts");

            migrationBuilder.CreateIndex(
                name: "IX_attempts_quiz_student",
                table: "attempts",
                columns: new[] { "quiz_id", "student_id" });

            migrationBuilder.CreateIndex(
                name: "UX_attempts_quiz_session_student",
                table: "attempts",
                columns: new[] { "quiz_session_id", "student_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_attempts_quiz_session_id",
                table: "attempts",
                column: "quiz_session_id",
                principalTable: "quiz_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // ---- Bỏ cột cũ ----
            migrationBuilder.DropIndex(
                name: "UX_quizzes_access_code",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "access_code",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "close_at",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "open_at",
                table: "quizzes");

            migrationBuilder.DropForeignKey(
                name: "fk_students_class_id",
                table: "students");

            migrationBuilder.DropIndex(
                name: "IX_students_class_id",
                table: "students");

            migrationBuilder.DropColumn(
                name: "class_id",
                table: "students");

            migrationBuilder.AlterColumn<long>(
                name: "organization_id",
                table: "students",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_students_organization_id",
                table: "students",
                column: "organization_id");

            migrationBuilder.AddForeignKey(
                name: "fk_students_organization_id",
                table: "students",
                column: "organization_id",
                principalTable: "organizations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ---- Học sinh: lớp của ghi danh đang học, không có thì ghi danh mới nhất ----
            migrationBuilder.AddColumn<long>(
                name: "class_id",
                table: "students",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql(Exec(
                "UPDATE s SET s.class_id = COALESCE(" +
                "(SELECT TOP 1 e.class_id FROM enrollments e WHERE e.student_id = s.id AND e.status = 'ACTIVE'), " +
                "(SELECT TOP 1 e.class_id FROM enrollments e WHERE e.student_id = s.id ORDER BY e.enrolled_at DESC, e.id DESC), " +
                "(SELECT TOP 1 c.id FROM classes c WHERE c.organization_id = s.organization_id ORDER BY c.id)) FROM students s;"));

            migrationBuilder.DropForeignKey(
                name: "fk_students_organization_id",
                table: "students");

            migrationBuilder.DropIndex(
                name: "IX_students_organization_id",
                table: "students");

            migrationBuilder.DropColumn(
                name: "organization_id",
                table: "students");

            migrationBuilder.AlterColumn<long>(
                name: "class_id",
                table: "students",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_students_class_id",
                table: "students",
                column: "class_id");

            migrationBuilder.AddForeignKey(
                name: "fk_students_class_id",
                table: "students",
                column: "class_id",
                principalTable: "classes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // ---- Bài kiểm tra: giờ và mã từ đợt sớm nhất ----
            migrationBuilder.AddColumn<string>(
                name: "access_code",
                table: "quizzes",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "close_at",
                table: "quizzes",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "open_at",
                table: "quizzes",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.Sql(Exec(
                "UPDATE q SET q.open_at = x.open_at, q.close_at = x.close_at, q.access_code = x.access_code FROM quizzes q " +
                "CROSS APPLY (SELECT TOP 1 y.open_at, y.close_at, y.access_code FROM quiz_sessions y JOIN assigned_lessons al ON al.id = y.assigned_lesson_id " +
                "WHERE y.quiz_id = q.id ORDER BY al.assigned_at, al.id) x;"));

            migrationBuilder.CreateIndex(
                name: "UX_quizzes_access_code",
                table: "quizzes",
                column: "access_code",
                unique: true,
                filter: "[access_code] IS NOT NULL");

            // ---- Lượt làm bài: mỗi em một lượt mỗi bài kiểm tra, giữ lượt sớm nhất ----
            migrationBuilder.Sql(Exec(
                "DELETE p FROM attempt_answer_parts p JOIN attempt_answers aa ON aa.id = p.attempt_answer_id JOIN attempts a ON a.id = aa.attempt_id " +
                "WHERE EXISTS (SELECT 1 FROM attempts b WHERE b.quiz_id = a.quiz_id AND b.student_id = a.student_id AND b.id < a.id);"));

            migrationBuilder.Sql(Exec(
                "DELETE aa FROM attempt_answers aa JOIN attempts a ON a.id = aa.attempt_id " +
                "WHERE EXISTS (SELECT 1 FROM attempts b WHERE b.quiz_id = a.quiz_id AND b.student_id = a.student_id AND b.id < a.id);"));

            migrationBuilder.Sql(Exec(
                "DELETE a FROM attempts a " +
                "WHERE EXISTS (SELECT 1 FROM attempts b WHERE b.quiz_id = a.quiz_id AND b.student_id = a.student_id AND b.id < a.id);"));

            migrationBuilder.DropForeignKey(
                name: "fk_attempts_quiz_session_id",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "UX_attempts_quiz_session_student",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "IX_attempts_quiz_student",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "quiz_session_id",
                table: "attempts");

            migrationBuilder.CreateIndex(
                name: "UX_attempts_quiz_student",
                table: "attempts",
                columns: new[] { "quiz_id", "student_id" },
                unique: true);

            migrationBuilder.DropTable(
                name: "enrollments");

            migrationBuilder.DropTable(
                name: "quiz_sessions");

            migrationBuilder.DropTable(
                name: "teaching_assignments");
        }
    }
}
