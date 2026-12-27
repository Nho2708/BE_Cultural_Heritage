using DSVHVN.Domain.Enums;
using DSVHVN.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration người duyệt hồ sơ và chuyển khuôn mẫu thành mô hình Three.js trên SQL Server: đúng thứ tự của máy chủ thật (migration mô hình Three.js đã chạy trước năm migration
/// của đợt góp ý hội đồng dù mã của chúng sớm hơn) với dữ liệu cũ và một mô hình Three.js đang hiển thị; hồ sơ đã chọn khuôn mẫu có mô hình bản nháp; hoàn tác rồi áp lại được.
/// </summary>
public sealed class ReconstructionReviewMigrationTests
{
    private const string OnProduction = "20261208040444_BoChuDeChuongTrinhTieuHoc";
    private const string LastCouncil = "20261216172113_ThamDinhSuKienVaHoSoDung3D";
    private const string ThreeJs = "20261217105821_AddThreeJsHeritageModels";
    private const string Review = "20261217143324_NguoiDuyetHoSoVaMoHinhKhuonMau";
    private const string LatestOnProduction = "20261220041227_AddModel3dAiGenerationTask";
    private const string SceneJson = """{"template":"stele-pavilion","mai":"hai tầng"}""";

    private sealed class Database : IAsyncDisposable
    {
        public string Name { get; } = LocalDb.NewTemporaryName();
        public AppDbContext Db { get; }
        public IMigrator Migrator { get; }

        public Database()
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(Name)).Options, TimeProvider.System);
            Migrator = Db.GetService<IMigrator>();
        }

        /// <summary>Chạy thẳng câu lệnh (câu có dấu ngoặc nhọn của JSON không đi qua EF).</summary>
        public async Task RunAsync(string sql)
        {
            await using var connection = new SqlConnection(LocalDb.ConnectionString(Name));
            await connection.OpenAsync();
            foreach (var batch in sql.ReplaceLineEndings("\n").Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = batch;
                await command.ExecuteNonQueryAsync();
            }
        }

        public Task<List<string>> RowsAsync(string sql) => Db.Database.SqlQueryRaw<string>(sql).ToListAsync();
        public Task<int> CountAsync(string sql) => Db.Database.SqlQueryRaw<int>(sql).SingleAsync();

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            LocalDb.Drop(Name);
        }
    }

    [LocalDbFact]
    public async Task The_council_migrations_apply_on_a_production_database_that_already_has_the_threejs_migration()
    {
        await using var d = new Database();
        await d.Migrator.MigrateAsync(OnProduction);
        // Máy chủ thật: các migration mô hình Three.js, câu hỏi đa phương tiện và AI dựng 3D được áp thêm, trên CSDL chưa có sáu migration của đợt góp ý hội đồng.
        await d.RunAsync(d.Migrator.GenerateScript(LastCouncil, ThreeJs));
        await d.RunAsync(d.Migrator.GenerateScript(Review, LatestOnProduction));
        Assert.Equal(5 + 1 + 1 + 1, (await d.Db.Database.GetPendingMigrationsAsync()).Count());
        Assert.Contains(ThreeJs, await d.Db.Database.GetAppliedMigrationsAsync());
        Assert.Contains(LatestOnProduction, await d.Db.Database.GetAppliedMigrationsAsync());

        await d.RunAsync($$"""
            INSERT INTO organizations (name) VALUES (N'Trường A');
            DECLARE @o bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
            INSERT INTO users (role_id, username, full_name) VALUES (1, N'qt.a', N'Quản trị A');
            INSERT INTO users (role_id, organization_id, username, full_name) VALUES (3, @o, N'gv.a', N'Giáo viên A'), (4, @o, N'hs.1', N'Học sinh 1');
            DECLARE @t bigint = (SELECT id FROM users WHERE username = N'gv.a');
            INSERT INTO classes (organization_id, teacher_id, name, grade, school_year, created_at) VALUES (@o, @t, N'8A1', 8, N'2026-2027', '2026-09-10');
            DECLARE @c bigint = (SELECT id FROM classes WHERE name = N'8A1');
            INSERT INTO students (user_id, class_id, student_code, full_name, is_active)
            VALUES ((SELECT id FROM users WHERE username = N'hs.1'), @c, N'HS000001', N'Học sinh 1', 1);
            INSERT INTO heritages (name, slug, status, created_at) VALUES (N'Văn Miếu', N'van-mieu', N'PUBLISHED', SYSUTCDATETIME()), (N'Chùa Một Cột', N'chua-mot-cot', N'PUBLISHED', SYSUTCDATETIME());
            DECLARE @h bigint = (SELECT id FROM heritages WHERE slug = N'van-mieu');
            INSERT INTO timelines (heritage_id, name) VALUES (@h, N'Thời Lý');
            INSERT INTO events (timeline_id, name, start_year) VALUES ((SELECT id FROM timelines WHERE heritage_id = @h), N'Dựng Văn Miếu', 1070);
            INSERT INTO heritage_models (heritage_id, title, file_url, file_format, scene_config_json, file_size_bytes, license_name, author, credit, status, created_at) VALUES
                (@h, N'Nhà bia', N'threejs://stele-pavilion', N'THREEJS', N'{{SceneJson}}', 60, N'Mô hình nhóm tự dựng', N'Nhóm', N'Nhóm · Mô hình nhóm tự dựng · Nhóm thực hiện', N'PUBLISHED', SYSUTCDATETIME());
            INSERT INTO heritage_models (heritage_id, title, file_url, file_format, file_size_bytes, license_name, author, credit, status, created_at) VALUES
                ((SELECT id FROM heritages WHERE slug = N'chua-mot-cot'), N'Tệp cũ', N'/files/models/0123456789abcdef0123456789abcdef.glb', N'GLB', 1024, N'CC BY 4.0', N'A', N'A · CC BY 4.0 · B', N'PUBLISHED', SYSUTCDATETIME());
            INSERT INTO lessons (teacher_id, class_id, title, status, access_code, created_at) VALUES (@t, @c, N'Bài 8A1', N'PUBLISHED', N'BH111111', '2026-10-01');
            DECLARE @l bigint = (SELECT id FROM lessons WHERE title = N'Bài 8A1');
            INSERT INTO lesson_heritages (lesson_id, heritage_id) VALUES (@l, @h);
            INSERT INTO lesson_sections (lesson_id, section_type, body, milestone_year, event_id, sort_order, created_at)
            VALUES (@l, N'MILESTONE', N'Dựng Văn Miếu', 1070, (SELECT id FROM events), 1, SYSUTCDATETIME());
            INSERT INTO quizzes (lesson_id, created_by, name, status, open_at, close_at, access_code, created_at)
            VALUES (@l, @t, N'Kiểm tra 8A1', N'PUBLISHED', '2026-10-10', '2026-10-20', N'KT111111', '2026-10-02');
            INSERT INTO attempts (quiz_id, student_id, status) VALUES ((SELECT id FROM quizzes), (SELECT id FROM students), N'SUBMITTED');
            """);

        await d.Migrator.MigrateAsync();

        Assert.Empty(await d.Db.Database.GetPendingMigrationsAsync());
        Assert.False(d.Db.Database.HasPendingModelChanges());
        // Dữ liệu cũ chuyển đủ: năm học, ghi danh, bài giao cho lớp giữ mã, đợt kiểm tra giữ mã và giờ, lượt làm bài.
        Assert.Equal(["8A1|2026-2027|HS000001|ACTIVE"], await d.RowsAsync("""
            SELECT c.name + '|' + y.name + '|' + s.student_code + '|' + e.status AS [Value] FROM classes c JOIN school_years y ON y.id = c.school_year_id
            JOIN enrollments e ON e.class_id = c.id JOIN students s ON s.id = e.student_id
            """));
        Assert.Equal(["Bài 8A1|BH111111|KT111111|2026-10-10|SUBMITTED"], await d.RowsAsync("""
            SELECT l.title + '|' + al.access_code + '|' + x.access_code + '|' + CONVERT(varchar(10), x.open_at, 23) + '|' + a.status AS [Value]
            FROM lessons l JOIN planned_lessons p ON p.lesson_id = l.id JOIN assigned_lessons al ON al.planned_lesson_id = p.id
            JOIN quiz_sessions x ON x.assigned_lesson_id = al.id JOIN attempts a ON a.quiz_session_id = x.id
            """));
        Assert.Equal(1, await d.CountAsync("SELECT COUNT(*) AS [Value] FROM lesson_sections WHERE event_id = (SELECT id FROM events) AND milestone_year = 1070"));
        // Hai mô hình 3D giữ nguyên, mô hình Three.js đọc được qua EF với cột mới của đợt góp ý.
        var models = await d.Db.HeritageModels.AsNoTracking().OrderBy(m => m.Title).ToListAsync();
        Assert.Equal([ModelFormat.THREEJS, ModelFormat.GLB], models.Select(m => m.FileFormat));
        Assert.Equal((SceneJson, ContentStatus.PUBLISHED, (long?)null), (models[0].SceneConfigJson, models[0].Status, models[0].ReconstructionId));
        Assert.Null(models[1].SceneConfigJson);
    }

    [LocalDbFact]
    public async Task Chosen_templates_become_threejs_drafts_and_rolling_back_restores_the_template_columns()
    {
        await using var d = new Database();
        await d.Migrator.MigrateAsync(ThreeJs);
        await d.RunAsync("""
            INSERT INTO users (role_id, username, full_name) VALUES (1, N'qt.a', N'Quản trị A');
            DECLARE @u bigint = (SELECT id FROM users WHERE username = N'qt.a');
            INSERT INTO heritages (name, slug, status, created_at) VALUES (N'Chùa Một Cột', N'chua-mot-cot', N'PUBLISHED', SYSUTCDATETIME());
            DECLARE @h bigint = (SELECT id FROM heritages);
            INSERT INTO reconstructions (heritage_id, title, target_period, method, status, template_key, template_params, created_by, created_at, published_at, deleted_at) VALUES
                (@h, N'1 đã xuất bản', N'Thời Lý', N'FROM_TEMPLATE', N'PUBLISHED', N'pagoda-tower', N'{"tiers":5,"mai":"ngói"}', @u, SYSUTCDATETIME(), SYSUTCDATETIME(), NULL),
                (@h, N'2 đang dựng', N'Thời Lý', N'FROM_TEMPLATE', N'MODELING', N'citadel-gate', NULL, @u, SYSUTCDATETIME(), NULL, NULL),
                (@h, N'3 chưa chọn', N'Thời Lý', N'FROM_TEMPLATE', N'COLLECTING', NULL, NULL, @u, SYSUTCDATETIME(), NULL, NULL),
                (@h, N'4 từ ảnh', N'Thời Lý', N'FROM_PHOTOS', N'COLLECTING', NULL, NULL, @u, SYSUTCDATETIME(), NULL, NULL),
                (@h, N'5 đã xóa', N'Thời Lý', N'FROM_TEMPLATE', N'CANCELLED', N'lake-tower', NULL, @u, SYSUTCDATETIME(), NULL, SYSUTCDATETIME());
            """);

        await d.Migrator.MigrateAsync();

        Assert.Equal(0, await d.CountAsync("SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('reconstructions') AND name IN ('template_key', 'template_params')"));
        var items = await d.Db.Reconstructions.AsNoTracking().Include(r => r.HeritageModel).OrderBy(r => r.Title).ToListAsync();
        Assert.Equal([true, true, false, false, true], items.Select(r => r.HeritageModel is not null));
        Assert.All(items, r => Assert.Equal(((long?)null, (DateTime?)null), (r.ReviewedBy, r.ReviewedAt)));
        var (published, modeling, deleted) = (items[0].HeritageModel!, items[1].HeritageModel!, items[4].HeritageModel!);
        // Không mô hình nào tự hiện công khai; chỉ hồ sơ đã xuất bản được ghi là gốc của mô hình.
        Assert.All(new[] { published, modeling, deleted }, m => Assert.Equal((ModelFormat.THREEJS, ContentStatus.DRAFT, "Quản trị A",
            "Quản trị A · Mô hình nhóm tự dựng · Nhóm thực hiện"), (m.FileFormat, m.Status, m.Author, m.Credit)));
        Assert.Equal((items[0].Id, (long?)null, (long?)null), (published.ReconstructionId!.Value, modeling.ReconstructionId, deleted.ReconstructionId));
        Assert.Equal((true, true, false), (published.DeletedAt is null, modeling.DeletedAt is null, deleted.DeletedAt is null));
        Assert.Equal(("threejs://pagoda-tower", "1 đã xuất bản"), (published.FileUrl, published.Title));
        Assert.Equal("pagoda-tower", Domain.Rules.HeritageModelRules.ExtractThreeJsTemplate(published.SceneConfigJson));
        Assert.Contains("\"tiers\":5", published.SceneConfigJson);
        Assert.Equal("""{"template":"citadel-gate"}""", modeling.SceneConfigJson);

        // Người duyệt và thời điểm duyệt phải đi cùng nhau.
        await Assert.ThrowsAsync<SqlException>(() => d.RunAsync("UPDATE reconstructions SET reviewed_by = created_by"));
        await Assert.ThrowsAsync<SqlException>(() => d.RunAsync("UPDATE reconstructions SET reviewed_at = SYSUTCDATETIME()"));
        await d.RunAsync("UPDATE reconstructions SET reviewed_by = created_by, reviewed_at = SYSUTCDATETIME() WHERE title = N'1 đã xuất bản'");

        // Hoàn tác: khuôn mẫu và tham số trở lại, ràng buộc cũ có lại, mô hình đã tạo còn; áp lại không tạo thêm mô hình.
        await d.Migrator.MigrateAsync(ThreeJs);
        Assert.Equal(["pagoda-tower|{\"tiers\":5,\"mai\":\"ngói\"}", "citadel-gate|{}", "-|-", "-|-", "lake-tower|{}"], await d.RowsAsync(
            "SELECT COALESCE(template_key, '-') + '|' + COALESCE(template_params, '-') AS [Value] FROM reconstructions ORDER BY title"));
        Assert.Equal(0, await d.CountAsync("SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('reconstructions') AND name IN ('reviewed_by', 'reviewed_at')"));
        await Assert.ThrowsAsync<SqlException>(() => d.RunAsync("UPDATE reconstructions SET template_key = N'lake-tower' WHERE method = N'FROM_PHOTOS'"));
        await d.Migrator.MigrateAsync();
        Assert.Equal(3, await d.CountAsync("SELECT COUNT(*) AS [Value] FROM heritage_models"));
        Assert.Equal(3, await d.CountAsync("SELECT COUNT(*) AS [Value] FROM reconstructions r JOIN heritage_models m ON m.id = r.heritage_model_id WHERE m.file_format = 'THREEJS'"));
    }
}
