using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration ghi danh, phân công giảng dạy và đợt kiểm tra chạy trên CSDL đã có học sinh thuộc lớp và bài kiểm tra có giờ, mã chung: mỗi em một ghi danh đang học
/// vào lớp cũ, mỗi lớp một phân công cho giáo viên chủ nhiệm, mỗi bài kiểm tra một đợt cho mỗi lớp được giao bài học (mã cũ về lớp được giao sớm nhất), lượt làm bài
/// thuộc đợt của lớp của em; hoàn tác trả lại lớp của em và giờ, mã của bài kiểm tra.
/// </summary>
public sealed class EnrollmentMigrationTests
{
    private const string BeforeEnrollments = "20261216152835_GiaoBaiHocChoNhieuLopTheoKeHoach";

    [LocalDbFact]
    public async Task Legacy_students_and_quizzes_become_enrollments_assignments_and_sessions_and_rolling_back_restores_them()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            async Task<List<string>> Rows(FormattableString sql) => await db.Database.SqlQuery<string>(sql).ToListAsync();
            async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();

            await migrator.MigrateAsync(BeforeEnrollments);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO organizations (name) VALUES (N'Trường A');
                DECLARE @o bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
                INSERT INTO users (role_id, organization_id, username, full_name) VALUES (3, @o, N'gv.a', N'Giáo viên A'), (3, @o, N'gv.b', N'Giáo viên B'),
                    (4, @o, N'hs.1', N'Học sinh 1'), (4, @o, N'hs.2', N'Học sinh 2');
                DECLARE @ta bigint = (SELECT id FROM users WHERE username = N'gv.a');
                DECLARE @tb bigint = (SELECT id FROM users WHERE username = N'gv.b');
                INSERT INTO school_years (organization_id, name, start_date, end_date, status) VALUES (@o, N'2026-2027', '2026-09-05', '2027-05-31', N'ACTIVE');
                DECLARE @y bigint = (SELECT id FROM school_years WHERE name = N'2026-2027');
                INSERT INTO classes (organization_id, teacher_id, name, grade, school_year_id) VALUES (@o, @ta, N'8A1', 8, @y), (@o, @tb, N'8A2', 8, @y);
                DECLARE @c1 bigint = (SELECT id FROM classes WHERE name = N'8A1');
                DECLARE @c2 bigint = (SELECT id FROM classes WHERE name = N'8A2');
                INSERT INTO students (user_id, class_id, student_code, full_name, is_active) VALUES
                    ((SELECT id FROM users WHERE username = N'hs.1'), @c1, N'HS000001', N'Học sinh 1', 1),
                    ((SELECT id FROM users WHERE username = N'hs.2'), @c2, N'HS000002', N'Học sinh 2', 1);
                INSERT INTO lessons (teacher_id, organization_id, grade_subject_id, title, status, created_at) VALUES (@ta, @o, 8, N'Bài 8', N'PUBLISHED', '2026-10-01');
                DECLARE @l bigint = (SELECT id FROM lessons WHERE title = N'Bài 8');
                INSERT INTO teaching_plans (school_year_id, grade_subject_id, created_by, created_at) VALUES (@y, 8, @ta, '2026-10-01');
                INSERT INTO planned_lessons (teaching_plan_id, lesson_id, sort_order, requires_previous)
                    VALUES ((SELECT id FROM teaching_plans WHERE school_year_id = @y), @l, 1, 0);
                DECLARE @pl bigint = (SELECT id FROM planned_lessons WHERE lesson_id = @l);
                INSERT INTO assigned_lessons (planned_lesson_id, class_id, access_code, assigned_by, assigned_at) VALUES
                    (@pl, @c2, N'BH222222', @tb, '2026-10-05'), (@pl, @c1, N'BH111111', @ta, '2026-10-01');
                INSERT INTO quizzes (lesson_id, created_by, name, status, open_at, close_at, access_code, created_at) VALUES
                    (@l, @ta, N'Kiểm tra mở', N'PUBLISHED', '2026-10-10', '2026-10-20', N'KT111111', '2026-10-02'),
                    (@l, @ta, N'Kiểm tra đóng', N'CLOSED', '2026-10-03', '2026-10-04', N'KT222222', '2026-10-02');
                DECLARE @q bigint = (SELECT id FROM quizzes WHERE name = N'Kiểm tra mở');
                INSERT INTO attempts (quiz_id, student_id, status) SELECT @q, s.id, N'SUBMITTED' FROM students s;
                """);

            await migrator.MigrateAsync();

            // Mỗi em một ghi danh đang học vào lớp cũ; trường của em là trường của lớp.
            Assert.Equal(["HS000001|8A1|ACTIVE|Trường A", "HS000002|8A2|ACTIVE|Trường A"], await Rows($"""
                SELECT s.student_code + '|' + c.name + '|' + e.status + '|' + o.name AS [Value] FROM enrollments e
                JOIN students s ON s.id = e.student_id JOIN classes c ON c.id = e.class_id JOIN organizations o ON o.id = s.organization_id ORDER BY s.student_code
                """));

            // Mỗi lớp một phân công: giáo viên chủ nhiệm dạy môn mặc định của khối.
            Assert.Equal(["8A1|gv.a|8", "8A2|gv.b|8"], await Rows($"""
                SELECT c.name + '|' + u.username + '|' + CAST(t.grade_subject_id AS varchar(3)) AS [Value] FROM teaching_assignments t
                JOIN classes c ON c.id = t.class_id JOIN users u ON u.id = t.teacher_id ORDER BY c.name
                """));

            // Mỗi bài kiểm tra một đợt cho mỗi lớp được giao bài học, chép giờ; mã cũ về lớp được giao sớm nhất; bài đã đóng thì đợt đã đóng.
            Assert.Equal(
            [
                "Kiểm tra mở|8A1|KT111111|ACTIVE|2026-10-10", "Kiểm tra mở|8A2|-|ACTIVE|2026-10-10",
                "Kiểm tra đóng|8A1|KT222222|CLOSED|2026-10-03", "Kiểm tra đóng|8A2|-|CLOSED|2026-10-03",
            ], await Rows($"""
                SELECT q.name + '|' + c.name + '|' + COALESCE(x.access_code, '-') + '|' + x.status + '|' + CONVERT(varchar(10), x.open_at, 23) AS [Value]
                FROM quiz_sessions x JOIN quizzes q ON q.id = x.quiz_id JOIN assigned_lessons al ON al.id = x.assigned_lesson_id JOIN classes c ON c.id = al.class_id
                ORDER BY q.id, c.name
                """));

            // Lượt làm bài thuộc đợt của lớp của em.
            Assert.Equal(["HS000001|8A1", "HS000002|8A2"], await Rows($"""
                SELECT s.student_code + '|' + c.name AS [Value] FROM attempts a JOIN students s ON s.id = a.student_id
                JOIN quiz_sessions x ON x.id = a.quiz_session_id JOIN assigned_lessons al ON al.id = x.assigned_lesson_id JOIN classes c ON c.id = al.class_id
                ORDER BY s.student_code
                """));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('students') AND name = 'class_id'"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('quizzes') AND name IN ('open_at', 'close_at', 'access_code')"));

            // Ràng buộc mới: mỗi em một ghi danh đang học, mỗi em một lượt mỗi đợt, mỗi lớp mỗi môn một giáo viên.
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO enrollments (student_id, class_id, enrolled_at, status) SELECT s.id, c.id, SYSUTCDATETIME(), N'ACTIVE' FROM students s, classes c WHERE s.student_code = N'HS000001' AND c.name = N'8A2'"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO attempts (quiz_id, quiz_session_id, student_id, status) SELECT TOP 1 quiz_id, quiz_session_id, student_id, N'SUBMITTED' FROM attempts"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO teaching_assignments (teacher_id, class_id, grade_subject_id, assigned_at) SELECT TOP 1 teacher_id, class_id, grade_subject_id, SYSUTCDATETIME() FROM teaching_assignments"));

            // Em 1 chuyển sang 8A2 và làm bài kiểm tra trong đợt của 8A2, rồi hoàn tác: em về lớp đang học, bài kiểm tra lấy giờ và mã của đợt sớm nhất,
            // chỉ giữ lượt sớm nhất của em.
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @s bigint = (SELECT id FROM students WHERE student_code = N'HS000001');
                UPDATE enrollments SET status = N'TRANSFERRED', left_at = SYSUTCDATETIME() WHERE student_id = @s;
                INSERT INTO enrollments (student_id, class_id, enrolled_at, status) SELECT @s, id, SYSUTCDATETIME(), N'ACTIVE' FROM classes WHERE name = N'8A2';
                INSERT INTO attempts (quiz_id, quiz_session_id, student_id, status)
                SELECT x.quiz_id, x.id, @s, N'SUBMITTED' FROM quiz_sessions x JOIN quizzes q ON q.id = x.quiz_id JOIN assigned_lessons al ON al.id = x.assigned_lesson_id
                JOIN classes c ON c.id = al.class_id WHERE q.name = N'Kiểm tra mở' AND c.name = N'8A2';
                """);
            await migrator.MigrateAsync(BeforeEnrollments);
            Assert.Equal(["HS000001|8A2", "HS000002|8A2"], await Rows($"SELECT s.student_code + '|' + c.name AS [Value] FROM students s JOIN classes c ON c.id = s.class_id ORDER BY s.student_code"));
            Assert.Equal(["Kiểm tra mở|KT111111|2026-10-20", "Kiểm tra đóng|KT222222|2026-10-04"], await Rows($"""
                SELECT name + '|' + access_code + '|' + CONVERT(varchar(10), close_at, 23) AS [Value] FROM quizzes ORDER BY id
                """));
            Assert.Equal(2, await Count($"SELECT COUNT(*) AS [Value] FROM attempts"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('enrollments', 'teaching_assignments', 'quiz_sessions')"));

            // Áp lại lần nữa vẫn chạy được trên dữ liệu đã hoàn tác.
            await migrator.MigrateAsync();
            Assert.Equal(2, await Count($"SELECT COUNT(*) AS [Value] FROM enrollments WHERE status = N'ACTIVE'"));
            Assert.Equal(4, await Count($"SELECT COUNT(*) AS [Value] FROM quiz_sessions"));
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
