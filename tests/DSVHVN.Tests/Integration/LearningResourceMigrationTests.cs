using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration học liệu cho câu hỏi và phần bài học trên SQL Server: ba bảng mới với ràng buộc đúng một nguồn, mô hình 3D chỉ từ mô hình 3D, chữ thay thế của ảnh
/// và mô hình 3D, đoạn phát, góc nhìn, tối đa 3 học liệu một câu; xóa phần bài học thì xóa dòng nối; ảnh cũ của câu giữ nguyên; hoàn tác xóa ba bảng và áp lại được.
/// </summary>
public sealed class LearningResourceMigrationTests
{
    private const string BeforeResources = "20261216160806_GhiDanhPhanCongVaDotKiemTra";

    [LocalDbFact]
    public async Task Resource_tables_enforce_their_rules_and_rolling_back_removes_them_while_old_question_images_stay()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();
            Task Run(string sql) => db.Database.ExecuteSqlRawAsync(sql);

            await migrator.MigrateAsync(BeforeResources);
            await Run("""
                INSERT INTO organizations (name) VALUES (N'Trường A');
                DECLARE @o bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
                INSERT INTO users (role_id, organization_id, username, full_name) VALUES (3, @o, N'gv.a', N'Giáo viên A');
                INSERT INTO heritages (name, slug, status, created_at) VALUES (N'Văn Miếu', N'van-mieu', N'PUBLISHED', SYSUTCDATETIME());
                DECLARE @h bigint = (SELECT id FROM heritages WHERE slug = N'van-mieu');
                INSERT INTO media (heritage_id, media_type, url, caption, credit) VALUES (@h, N'IMAGE', N'https://example.org/khue-van-cac.jpg', N'Khuê Văn Các', N'A · CC BY 4.0 · B');
                INSERT INTO heritage_models (heritage_id, file_url, file_format, file_size_bytes, license_name, author, credit, status, created_at)
                VALUES (@h, N'/files/models/0123456789abcdef0123456789abcdef.glb', N'GLB', 1024, N'CC BY 4.0', N'A', N'A · CC BY 4.0 · B', N'PUBLISHED', SYSUTCDATETIME());
                INSERT INTO questions (heritage_id, created_by, content, question_type, image_url, review_status)
                VALUES (@h, (SELECT id FROM users WHERE username = N'gv.a'), N'Câu cũ có hình', N'TRUE_FALSE', N'https://example.org/khue-van-cac.jpg', N'APPROVED');
                """);

            await migrator.MigrateAsync();
            await Run("""
                DECLARE @o bigint = (SELECT id FROM organizations WHERE name = N'Trường A');
                DECLARE @u bigint = (SELECT id FROM users WHERE username = N'gv.a');
                INSERT INTO learning_resources (organization_id, resource_type, media_id, title, alt_text, created_by, created_at)
                VALUES (@o, N'IMAGE', (SELECT TOP 1 id FROM media), N'Khuê Văn Các', N'Gác hai tầng', @u, SYSUTCDATETIME());
                INSERT INTO learning_resources (organization_id, resource_type, heritage_model_id, title, alt_text, camera_orbit, created_by, created_at)
                VALUES (@o, N'MODEL_3D', (SELECT TOP 1 id FROM heritage_models), N'Mô hình', N'Gác hai tầng', N'45deg 75deg 105%', @u, SYSUTCDATETIME());
                INSERT INTO learning_resources (organization_id, resource_type, file_url, title, start_second, end_second, created_by, created_at)
                VALUES (NULL, N'AUDIO', N'/files/am-thanh/0123456789abcdef0123456789abcdef.mp3', N'Tiếng chuông', 2, 9, @u, SYSUTCDATETIME());
                INSERT INTO learning_resources (organization_id, resource_type, file_url, title, created_by, created_at)
                VALUES (@o, N'VIDEO', N'/files/video/0123456789abcdef0123456789abcdef.mp4', N'Lễ hội', @u, SYSUTCDATETIME());
                DECLARE @q bigint = (SELECT TOP 1 id FROM questions);
                INSERT INTO question_resources (question_id, resource_id, sort_order) SELECT @q, id, ROW_NUMBER() OVER (ORDER BY id) FROM learning_resources WHERE id <= (SELECT MIN(id) + 2 FROM learning_resources);
                """);
            Assert.Equal(3, await Count($"SELECT COUNT(*) AS [Value] FROM question_resources"));
            Assert.Equal(1, await Count($"SELECT COUNT(*) AS [Value] FROM questions WHERE image_url IS NOT NULL"));

            const string user = "(SELECT id FROM users WHERE username = N'gv.a')";
            // Đúng một nguồn; mô hình 3D chỉ từ mô hình 3D và ngược lại; chữ thay thế; đoạn phát; góc nhìn chỉ ở mô hình 3D; loại lạ.
            foreach (var bad in new[]
            {
                "(N'IMAGE', NULL, NULL, NULL, N'x', NULL, NULL, NULL)",
                "(N'IMAGE', (SELECT TOP 1 id FROM media), NULL, N'/files/x', N'x', NULL, NULL, NULL)",
                "(N'MODEL_3D', NULL, NULL, N'/files/x', N'x', NULL, NULL, NULL)",
                "(N'IMAGE', NULL, (SELECT TOP 1 id FROM heritage_models), NULL, N'x', NULL, NULL, NULL)",
                "(N'IMAGE', NULL, NULL, N'/files/x', NULL, NULL, NULL, NULL)",
                "(N'MODEL_3D', NULL, (SELECT TOP 1 id FROM heritage_models), NULL, NULL, NULL, NULL, NULL)",
                "(N'AUDIO', NULL, NULL, N'/files/x', NULL, 9, 3, NULL)",
                "(N'IMAGE', NULL, NULL, N'/files/x', N'x', 1, 5, NULL)",
                "(N'VIDEO', NULL, NULL, N'/files/x', NULL, NULL, NULL, N'0deg 75deg 105%')",
                "(N'PDF', NULL, NULL, N'/files/x', N'x', NULL, NULL, NULL)",
            })
            {
                await Assert.ThrowsAnyAsync<Exception>(() => Run($"""
                    INSERT INTO learning_resources (resource_type, media_id, heritage_model_id, file_url, alt_text, start_second, end_second, camera_orbit, title, created_by, created_at)
                    SELECT t.*, N'Sai', {user}, SYSUTCDATETIME() FROM (VALUES {bad}) AS t (a, b, c, d, e, f, g, h)
                    """));
            }

            // Tối đa 3 học liệu một câu (thứ tự 1-3, không trùng thứ tự).
            await Assert.ThrowsAnyAsync<Exception>(() => Run("""
                INSERT INTO question_resources (question_id, resource_id, sort_order) SELECT TOP 1 (SELECT TOP 1 id FROM questions), MAX(id), 4 FROM learning_resources
                """));
            await Assert.ThrowsAnyAsync<Exception>(() => Run("""
                INSERT INTO question_resources (question_id, resource_id, sort_order) SELECT TOP 1 (SELECT TOP 1 id FROM questions), MAX(id), 1 FROM learning_resources
                """));

            // Hoàn tác: ba bảng mới biến mất, câu cũ còn nguyên hình; áp lại được.
            await migrator.MigrateAsync(BeforeResources);
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('learning_resources', 'question_resources', 'lesson_section_resources')"));
            Assert.Equal(1, await Count($"SELECT COUNT(*) AS [Value] FROM questions WHERE image_url IS NOT NULL"));
            await migrator.MigrateAsync();
            Assert.Equal(3, await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('learning_resources', 'question_resources', 'lesson_section_resources')"));
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
