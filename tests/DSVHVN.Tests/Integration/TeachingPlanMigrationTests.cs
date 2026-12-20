using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration giao bài học cho nhiều lớp theo kế hoạch dạy học chạy trên CSDL đã có bài học cũ (mỗi bài thuộc một lớp, mã nằm ở bài): bài nhận trường và môn của khối của lớp,
/// mỗi cặp (năm học, môn của khối) thành một kế hoạch, bài vào kế hoạch theo thứ tự tạo và được giao cho lớp cũ giữ nguyên mã; thông báo cũ trỏ tới lần giao cho lớp của em;
/// hoàn tác trả lại lớp và mã của bài.
/// </summary>
public sealed class TeachingPlanMigrationTests
{
    private const string BeforeTeachingPlans = "20261216144336_ThemKhoiMonHocVaNamHoc";

    [LocalDbFact]
    public async Task Legacy_lessons_become_planned_and_assigned_to_their_class_with_the_same_code_and_rolling_back_restores_them()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            async Task<List<string>> Rows(FormattableString sql) => await db.Database.SqlQuery<string>(sql).ToListAsync();
            async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();

            await migrator.MigrateAsync(BeforeTeachingPlans);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO organizations (name) VALUES (N'Trường A');
                DECLARE @o bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
                INSERT INTO users (role_id, organization_id, username, full_name) VALUES (3, @o, N'gv.a', N'Giáo viên A'), (3, @o, N'gv.b', N'Giáo viên B'),
                    (4, @o, N'hs.1', N'Học sinh 1'), (4, @o, N'hs.2', N'Học sinh 2');
                DECLARE @ta bigint = (SELECT id FROM users WHERE username = N'gv.a');
                DECLARE @tb bigint = (SELECT id FROM users WHERE username = N'gv.b');
                INSERT INTO school_years (organization_id, name, start_date, end_date, status) VALUES
                    (@o, N'2025-2026', '2025-09-05', '2026-05-31', N'CLOSED'), (@o, N'2026-2027', '2026-09-05', '2027-05-31', N'ACTIVE');
                DECLARE @y1 bigint = (SELECT id FROM school_years WHERE name = N'2025-2026');
                DECLARE @y2 bigint = (SELECT id FROM school_years WHERE name = N'2026-2027');
                INSERT INTO classes (organization_id, teacher_id, name, grade, school_year_id) VALUES
                    (@o, @ta, N'8A1', 8, @y2), (@o, @tb, N'8A2', 8, @y2), (@o, @ta, N'11A1', 11, @y2), (@o, @ta, N'8A9', 8, @y1);
                DECLARE @c81 bigint = (SELECT id FROM classes WHERE name = N'8A1');
                DECLARE @c82 bigint = (SELECT id FROM classes WHERE name = N'8A2');
                DECLARE @c11 bigint = (SELECT id FROM classes WHERE name = N'11A1');
                DECLARE @cold bigint = (SELECT id FROM classes WHERE name = N'8A9');
                INSERT INTO lessons (teacher_id, class_id, title, status, access_code, sample_status, created_at) VALUES
                    (@ta, @c81, N'Bài hai 8A1', N'PUBLISHED', N'BH222222', NULL, '2026-10-02'),
                    (@ta, @c81, N'Bài một 8A1', N'PUBLISHED', N'BH111111', N'APPROVED', '2026-10-01'),
                    (@tb, @c82, N'Bài của 8A2', N'PUBLISHED', N'BH333333', NULL, '2026-09-20'),
                    (@ta, @c81, N'Bài nháp 8A1', N'DRAFT', NULL, NULL, '2026-10-03'),
                    (@ta, @c11, N'Bài 11A1', N'PUBLISHED', N'BH444444', NULL, '2026-10-01'),
                    (@ta, @cold, N'Bài năm trước', N'ARCHIVED', N'BH555555', NULL, '2025-10-01');
                INSERT INTO students (user_id, class_id, student_code, full_name, is_active) VALUES
                    ((SELECT id FROM users WHERE username = N'hs.1'), @c81, N'HS000001', N'Học sinh 1', 1),
                    ((SELECT id FROM users WHERE username = N'hs.2'), @c82, N'HS000002', N'Học sinh 2', 1);
                INSERT INTO student_notifications (student_id, kind, lesson_id, title, body, sent_by, created_at)
                SELECT s.id, N'LESSON', l.id, N'Bài học mới', N'Em mở bài nhé.', l.teacher_id, '2026-10-05'
                FROM students s JOIN lessons l ON l.class_id = s.class_id WHERE l.title IN (N'Bài một 8A1', N'Bài của 8A2');
                """);

            await migrator.MigrateAsync();

            // Bài nhận trường và môn của khối của lớp cũ (môn nạp sẵn của khối g có mã g); thư viện bài mẫu giữ nguyên.
            Assert.Equal(
            [
                "Bài hai 8A1|8|-", "Bài một 8A1|8|APPROVED", "Bài của 8A2|8|-", "Bài nháp 8A1|8|-", "Bài 11A1|11|-", "Bài năm trước|8|-",
            ], await Rows($"""
                SELECT l.title + '|' + CAST(l.grade_subject_id AS varchar(3)) + '|' + COALESCE(l.sample_status, '-') AS [Value]
                FROM lessons l JOIN organizations o ON o.id = l.organization_id ORDER BY l.id
                """));

            // Mỗi cặp (năm học, môn của khối) một kế hoạch; bài xếp theo thứ tự tạo, chưa bật "phải học xong bài trước"; giao cho lớp cũ giữ mã cũ.
            Assert.Equal(
            [
                "2025-2026|8|1|Bài năm trước|8A9|BH555555|0",
                "2026-2027|11|1|Bài 11A1|11A1|BH444444|0",
                "2026-2027|8|1|Bài của 8A2|8A2|BH333333|0",
                "2026-2027|8|2|Bài một 8A1|8A1|BH111111|0",
                "2026-2027|8|3|Bài hai 8A1|8A1|BH222222|0",
                "2026-2027|8|4|Bài nháp 8A1|8A1|-|0",
            ], await Rows($"""
                SELECT y.name + '|' + CAST(tp.grade_subject_id AS varchar(3)) + '|' + CAST(pl.sort_order AS varchar(5)) + '|' + l.title + '|' + c.name + '|'
                       + COALESCE(al.access_code, '-') + '|' + CAST(pl.requires_previous AS varchar(1)) AS [Value]
                FROM assigned_lessons al
                JOIN planned_lessons pl ON pl.id = al.planned_lesson_id JOIN teaching_plans tp ON tp.id = pl.teaching_plan_id
                JOIN school_years y ON y.id = tp.school_year_id JOIN lessons l ON l.id = pl.lesson_id JOIN classes c ON c.id = al.class_id
                ORDER BY y.name, tp.grade_subject_id DESC, pl.sort_order
                """));
            Assert.Equal(["gv.a", "gv.a", "gv.b"], await Rows($"""
                SELECT u.username AS [Value] FROM teaching_plans tp JOIN users u ON u.id = tp.created_by JOIN school_years y ON y.id = tp.school_year_id
                ORDER BY y.name, tp.grade_subject_id DESC
                """));

            // Thông báo cũ trỏ tới lần giao cho lớp của em nhận; lúc gửi thông báo ghi vào lần giao.
            Assert.Equal(["Bài một 8A1|8A1", "Bài của 8A2|8A2"], await Rows($"""
                SELECT l.title + '|' + c.name AS [Value] FROM student_notifications n
                JOIN assigned_lessons al ON al.id = n.assigned_lesson_id JOIN classes c ON c.id = al.class_id
                JOIN planned_lessons pl ON pl.id = al.planned_lesson_id JOIN lessons l ON l.id = pl.lesson_id ORDER BY l.id
                """));
            Assert.Equal(2, await Count($"SELECT COUNT(*) AS [Value] FROM assigned_lessons WHERE notified_at IS NOT NULL"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('lessons') AND name IN ('class_id', 'access_code')"));

            // Ràng buộc mới: mã không trùng, một lớp chỉ được giao một bài một lần, hạn sau giờ mở.
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "UPDATE assigned_lessons SET access_code = N'BH111111' WHERE access_code = N'BH222222'"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO assigned_lessons (planned_lesson_id, class_id, assigned_by, assigned_at) SELECT TOP 1 planned_lesson_id, class_id, assigned_by, SYSUTCDATETIME() FROM assigned_lessons"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "UPDATE assigned_lessons SET open_at = '2026-12-20', due_at = '2026-12-01' WHERE access_code = N'BH111111'"));

            // Một bài giao thêm cho lớp thứ hai rồi hoàn tác: bài trở về lớp của lần giao sớm nhất cùng mã; ba bảng mới bị xóa.
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO assigned_lessons (planned_lesson_id, class_id, access_code, assigned_by, assigned_at)
                SELECT al.planned_lesson_id, (SELECT id FROM classes WHERE name = N'8A2'), N'BH666666', al.assigned_by, DATEADD(day, 1, SYSUTCDATETIME())
                FROM assigned_lessons al WHERE al.access_code = N'BH111111';
                """);
            await migrator.MigrateAsync(BeforeTeachingPlans);
            Assert.Equal(
            [
                "Bài hai 8A1|8A1|BH222222", "Bài một 8A1|8A1|BH111111", "Bài của 8A2|8A2|BH333333", "Bài nháp 8A1|8A1|-", "Bài 11A1|11A1|BH444444", "Bài năm trước|8A9|BH555555",
            ], await Rows($"SELECT l.title + '|' + c.name + '|' + COALESCE(l.access_code, '-') AS [Value] FROM lessons l JOIN classes c ON c.id = l.class_id ORDER BY l.id"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('teaching_plans', 'planned_lessons', 'assigned_lessons')"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('lessons') AND name IN ('organization_id', 'grade_subject_id')"));
            Assert.Equal(2, await Count($"SELECT COUNT(*) AS [Value] FROM student_notifications"));

            // Áp lại lần nữa vẫn chạy được trên dữ liệu đã hoàn tác.
            await migrator.MigrateAsync();
            Assert.Equal(6, await Count($"SELECT COUNT(*) AS [Value] FROM assigned_lessons"));
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
