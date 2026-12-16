using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration thêm khối, môn học và năm học chạy trên CSDL đã có dữ liệu cũ (như máy chủ thật): năm học của lớp dạng chữ chuyển thành bảng năm học theo từng trường,
/// giá trị trống hoặc sai lấy năm học chứa ngày tạo lớp; môn và khối của chủ đề chuyển thành môn của khối, môn chưa có thì thêm; hoàn tác trả lại cột cũ cùng dữ liệu.
/// </summary>
public sealed class GradeSubjectMigrationTests
{
    private const string BeforeGradeSubjects = "20261208040444_BoChuDeChuongTrinhTieuHoc";

    [LocalDbFact]
    public async Task Legacy_class_years_and_topic_subjects_move_to_the_new_tables_and_rolling_back_restores_the_old_columns()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            async Task<List<string>> Rows(FormattableString sql) => await db.Database.SqlQuery<string>(sql).ToListAsync();
            async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();

            await migrator.MigrateAsync(BeforeGradeSubjects);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO organizations (name) VALUES (N'Trường A'), (N'Trường B');
                DECLARE @a bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
                DECLARE @b bigint = (SELECT id FROM organizations WHERE name = N'Trường B');
                INSERT INTO users (role_id, organization_id, username, full_name) VALUES (3, @a, N'gv.a', N'Giáo viên A'), (3, @b, N'gv.b', N'Giáo viên B');
                DECLARE @ta bigint = (SELECT id FROM users WHERE username = N'gv.a');
                DECLARE @tb bigint = (SELECT id FROM users WHERE username = N'gv.b');
                INSERT INTO classes (organization_id, teacher_id, name, grade, school_year, created_at) VALUES
                    (@a, @ta, N'6A', 6, N'2025-2026', '2025-09-10'),
                    (@a, @ta, N'6B', 6, N' 2025-2026 ', '2025-09-10'),
                    (@a, @ta, N'7A', 7, NULL, '2026-10-01'),
                    (@a, @ta, N'7B', 7, N'abc', '2026-03-01'),
                    (@a, @ta, N'8A', 8, N'2026-2028', '2026-08-01'),
                    (@b, @tb, N'9A', 9, N'2025-2026', '2025-09-10');
                INSERT INTO curriculum_topics (subject, grade, group_title, title, sort_order) VALUES
                    (N' Lịch sử ', 8, N'Nhóm cũ', N'Chủ đề khối 8', 1),
                    (N'Giáo dục địa phương', 7, N'Nhóm cũ', N'Chủ đề môn mới', 1),
                    (N'', 9, N'Nhóm cũ', N'Chủ đề không ghi môn', 1),
                    (N'lịch sử', 11, N'Nhóm cũ', N'Chủ đề viết thường', 1);
                """);
            var seededTopics = await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics WHERE group_title <> N'Nhóm cũ'");
            Assert.True(seededTopics > 0);

            await migrator.MigrateAsync();

            // Năm học theo từng trường, mặc định 05/09 - 31/05, đang mở.
            Assert.Equal(
            [
                "Trường A|2025-2026|2025-09-05|2026-05-31|ACTIVE",
                "Trường A|2026-2027|2026-09-05|2027-05-31|ACTIVE",
                "Trường B|2025-2026|2025-09-05|2026-05-31|ACTIVE",
            ], await Rows($"""
                SELECT o.name + '|' + y.name + '|' + CONVERT(varchar(10), y.start_date, 23) + '|' + CONVERT(varchar(10), y.end_date, 23) + '|' + y.status AS [Value]
                FROM school_years y JOIN organizations o ON o.id = y.organization_id ORDER BY o.name, y.name
                """));
            Assert.Equal(["6A|2025-2026", "6B|2025-2026", "7A|2026-2027", "7B|2025-2026", "8A|2026-2027", "9A|2025-2026"], await Rows($"""
                SELECT c.name + '|' + y.name AS [Value] FROM classes c JOIN school_years y ON y.id = c.school_year_id AND y.organization_id = c.organization_id ORDER BY c.name
                """));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('classes') AND name = 'school_year'"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('classes') AND name = 'school_year_id' AND is_nullable = 1"));

            // Môn chưa có thì thêm sau các môn nạp sẵn; mỗi cặp khối - môn chưa có thì thêm; môn trống lấy môn mặc định của khối.
            Assert.Equal(["Tự nhiên và Xã hội|10", "Lịch sử và Địa lí|20", "Lịch sử|30", "Giáo dục địa phương|110"],
                await Rows($"SELECT name + '|' + CAST(sort_order AS varchar(10)) AS [Value] FROM subjects ORDER BY sort_order"));
            Assert.Equal(14, await Count($"SELECT COUNT(*) AS [Value] FROM grade_subjects"));
            Assert.Equal(
            [
                "Chủ đề khối 8|8|Lịch sử",
                "Chủ đề không ghi môn|9|Lịch sử và Địa lí",
                "Chủ đề môn mới|7|Giáo dục địa phương",
                "Chủ đề viết thường|11|Lịch sử",
            ], await Rows($"""
                SELECT t.title + '|' + CAST(gs.grade_id AS varchar(3)) + '|' + s.name AS [Value]
                FROM curriculum_topics t JOIN grade_subjects gs ON gs.id = t.grade_subject_id JOIN subjects s ON s.id = gs.subject_id
                WHERE t.group_title = N'Nhóm cũ' ORDER BY t.title
                """));
            Assert.Equal(seededTopics, await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics WHERE grade_subject_id = 10"));   // chủ đề nạp sẵn lớp 10 Lịch sử
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('curriculum_topics') AND name IN ('subject', 'grade')"));

            // Ràng buộc mới chặn dữ liệu sai.
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO school_years (organization_id, name, start_date, end_date, status) SELECT TOP 1 id, N'2030-2032', '2030-09-05', '2031-05-31', N'ACTIVE' FROM organizations"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO school_years (organization_id, name, start_date, end_date, status) SELECT TOP 1 id, N'2030-2031', '2031-09-05', '2031-05-31', N'ACTIVE' FROM organizations"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("UPDATE classes SET grade = 13 WHERE name = N'6A'"));

            // Hoàn tác: cột cũ trở lại cùng dữ liệu, bốn bảng mới bị xóa.
            await migrator.MigrateAsync(BeforeGradeSubjects);
            Assert.Equal(["6A|2025-2026", "6B|2025-2026", "7A|2026-2027", "7B|2025-2026", "8A|2026-2027", "9A|2025-2026"],
                await Rows($"SELECT name + '|' + school_year AS [Value] FROM classes ORDER BY name"));
            Assert.Equal(
            [
                "Chủ đề khối 8|8|Lịch sử",
                "Chủ đề không ghi môn|9|Lịch sử và Địa lí",
                "Chủ đề môn mới|7|Giáo dục địa phương",
                "Chủ đề viết thường|11|Lịch sử",
            ], await Rows($"SELECT title + '|' + CAST(grade AS varchar(3)) + '|' + subject AS [Value] FROM curriculum_topics WHERE group_title = N'Nhóm cũ' ORDER BY title"));
            Assert.Equal(seededTopics, await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics WHERE grade = 10 AND subject = N'Lịch sử'"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('grades', 'subjects', 'grade_subjects', 'school_years')"));

            // Áp lại lần nữa vẫn chạy được trên dữ liệu đã hoàn tác.
            await migrator.MigrateAsync();
            Assert.Equal(3, await Count($"SELECT COUNT(*) AS [Value] FROM school_years"));
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
