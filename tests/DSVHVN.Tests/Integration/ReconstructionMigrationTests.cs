using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Migration thẩm định sự kiện và hồ sơ dựng 3D trên SQL Server: sáu bảng mới và cột <c>heritage_models.reconstruction_id</c>, các CHECK (kết quả thẩm định, cách dựng,
/// trạng thái, người duyệt và thời điểm duyệt cùng có hoặc cùng trống, tư liệu có tệp hoặc nguồn, bước đã xong có thời điểm xong), xóa sự kiện thì xóa lịch sử thẩm định,
/// xóa nguồn thì gỡ dòng nối; sự kiện của hồ sơ không xóa được; hoàn tác xóa sạch và áp lại được, dữ liệu cũ giữ nguyên.
/// </summary>
public sealed class ReconstructionMigrationTests
{
    private const string BeforeReconstructions = "20261216163543_ThemHocLieuChoCauHoiVaPhanBaiHoc";

    private static readonly string[] Tables =
    [
        "event_verifications", "event_verification_references", "reconstructions", "reconstruction_events", "reconstruction_materials", "reconstruction_steps",
    ];

    [LocalDbFact]
    public async Task Reconstruction_tables_enforce_their_rules_and_rolling_back_removes_them_while_old_data_stays()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();
            Task Run(string sql) => db.Database.ExecuteSqlRawAsync(sql);
            var newTablesSql = "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN (" + string.Join(", ", Tables.Select(t => "'" + t + "'")) + ")";
            async Task<int> NewTables() =>
                await db.Database.SqlQueryRaw<int>(newTablesSql).SingleAsync();

            await migrator.MigrateAsync(BeforeReconstructions);
            await Run("""
                INSERT INTO users (role_id, username, full_name) VALUES (1, N'qt.a', N'Quản trị A');
                INSERT INTO heritages (name, slug, status, created_at) VALUES (N'Chùa Một Cột', N'chua-mot-cot', N'PUBLISHED', SYSUTCDATETIME());
                DECLARE @h bigint = (SELECT id FROM heritages WHERE slug = N'chua-mot-cot');
                INSERT INTO timelines (heritage_id, name) VALUES (@h, N'Thời Lý');
                INSERT INTO events (timeline_id, name, start_year) VALUES ((SELECT id FROM timelines WHERE heritage_id = @h), N'Dựng chùa', 1049);
                INSERT INTO events (timeline_id, name, start_year) VALUES ((SELECT id FROM timelines WHERE heritage_id = @h), N'Trùng tu', 1105);
                INSERT INTO heritage_references (heritage_id, title, source_type) VALUES (@h, N'Đại Việt sử ký toàn thư', N'BOOK');
                INSERT INTO heritage_models (heritage_id, file_url, file_format, file_size_bytes, license_name, author, credit, status, created_at)
                VALUES (@h, N'/files/models/0123456789abcdef0123456789abcdef.glb', N'GLB', 1024, N'CC BY 4.0', N'A', N'A · CC BY 4.0', N'DRAFT', SYSUTCDATETIME());
                """);

            await migrator.MigrateAsync();
            Assert.Equal(Tables.Length, await NewTables());
            Assert.Equal(1, await Count($"SELECT COUNT(*) AS [Value] FROM heritage_models WHERE reconstruction_id IS NULL"));

            await Run("""
                DECLARE @u bigint = (SELECT id FROM users WHERE username = N'qt.a');
                DECLARE @h bigint = (SELECT id FROM heritages WHERE slug = N'chua-mot-cot');
                DECLARE @e bigint = (SELECT id FROM events WHERE name = N'Dựng chùa');
                INSERT INTO event_verifications (event_id, reviewer_name, recorded_by, result, verified_at, created_at)
                VALUES (@e, N'PGS. A', @u, N'CONFIRMED', SYSUTCDATETIME(), SYSUTCDATETIME());
                INSERT INTO event_verification_references (verification_id, reference_id)
                VALUES ((SELECT MAX(id) FROM event_verifications), (SELECT id FROM heritage_references));
                INSERT INTO event_verifications (event_id, reviewer_name, recorded_by, result, verified_at, created_at)
                VALUES ((SELECT id FROM events WHERE name = N'Trùng tu'), N'PGS. A', @u, N'REJECTED', SYSUTCDATETIME(), SYSUTCDATETIME());
                INSERT INTO reconstructions (heritage_id, title, target_period, method, status, heritage_model_id, created_by, created_at)
                VALUES (@h, N'Dựng lại', N'Thời Lý', N'FROM_PHOTOS', N'MODELING', (SELECT id FROM heritage_models), @u, SYSUTCDATETIME());
                DECLARE @r bigint = (SELECT MAX(id) FROM reconstructions);
                INSERT INTO reconstruction_events (reconstruction_id, event_id) VALUES (@r, @e);
                INSERT INTO reconstruction_materials (reconstruction_id, material_type, title, source_url, created_at) VALUES (@r, N'MAP', N'Bản đồ', N'https://example.org', SYSUTCDATETIME());
                INSERT INTO reconstruction_steps (reconstruction_id, sort_order, name, status) VALUES (@r, 1, N'Chụp ảnh', N'TODO');
                INSERT INTO reconstruction_steps (reconstruction_id, sort_order, name, status, completed_at) VALUES (@r, 2, N'Ghép ảnh', N'DONE', SYSUTCDATETIME());
                UPDATE heritage_models SET reconstruction_id = @r;
                """);

            const string user = "(SELECT id FROM users WHERE username = N'qt.a')";
            const string heritage = "(SELECT id FROM heritages WHERE slug = N'chua-mot-cot')";
            const string dossier = "(SELECT MAX(id) FROM reconstructions)";
            foreach (var bad in new[]
            {
                $"INSERT INTO event_verifications (event_id, reviewer_name, recorded_by, result, verified_at, created_at) VALUES ((SELECT MIN(id) FROM events), N'A', {user}, N'MAYBE', SYSUTCDATETIME(), SYSUTCDATETIME())",
                $"INSERT INTO reconstructions (heritage_id, title, target_period, method, status, created_by, created_at) VALUES ({heritage}, N'X', N'Y', N'FROM_AIR', N'COLLECTING', {user}, SYSUTCDATETIME())",
                $"INSERT INTO reconstructions (heritage_id, title, target_period, method, status, created_by, created_at) VALUES ({heritage}, N'X', N'Y', N'FROM_PHOTOS', N'DONE', {user}, SYSUTCDATETIME())",
                $"INSERT INTO reconstructions (heritage_id, title, target_period, method, status, reviewed_by, created_by, created_at) VALUES ({heritage}, N'X', N'Y', N'FROM_PHOTOS', N'MODELING', {user}, {user}, SYSUTCDATETIME())",
                $"INSERT INTO reconstructions (heritage_id, title, target_period, method, status, reviewed_at, created_by, created_at) VALUES ({heritage}, N'X', N'Y', N'FROM_PHOTOS', N'MODELING', SYSUTCDATETIME(), {user}, SYSUTCDATETIME())",
                $"INSERT INTO reconstructions (heritage_id, title, target_period, method, status, created_by, created_at) VALUES ({heritage}, N'X', N'Y', N'FROM_TEMPLATE', N'PUBLISHED', {user}, SYSUTCDATETIME())",
                $"INSERT INTO reconstruction_materials (reconstruction_id, material_type, title, created_at) VALUES ({dossier}, N'MAP', N'Không nguồn', SYSUTCDATETIME())",
                $"INSERT INTO reconstruction_materials (reconstruction_id, material_type, title, source_url, created_at) VALUES ({dossier}, N'VIDEO', N'X', N'https://x', SYSUTCDATETIME())",
                $"INSERT INTO reconstruction_steps (reconstruction_id, sort_order, name, status) VALUES ({dossier}, 3, N'X', N'DONE')",
                $"INSERT INTO reconstruction_steps (reconstruction_id, sort_order, name, status, completed_at) VALUES ({dossier}, 4, N'X', N'TODO', SYSUTCDATETIME())",
                $"INSERT INTO reconstruction_steps (reconstruction_id, sort_order, name, status) VALUES ({dossier}, 1, N'Trùng thứ tự', N'TODO')",
                "DELETE FROM events WHERE name = N'Dựng chùa'",
            })
            {
                await Assert.ThrowsAnyAsync<Exception>(() => Run(bad));
            }

            // Xóa nguồn: gỡ dòng nối, lần thẩm định còn. Xóa sự kiện không thuộc hồ sơ: lịch sử thẩm định đi theo.
            await Run("DELETE FROM heritage_references");
            Assert.Equal((0, 2), (await Count($"SELECT COUNT(*) AS [Value] FROM event_verification_references"),
                await Count($"SELECT COUNT(*) AS [Value] FROM event_verifications")));
            await Run("DELETE FROM events WHERE name = N'Trùng tu'");
            Assert.Equal(1, await Count($"SELECT COUNT(*) AS [Value] FROM event_verifications"));

            // Hoàn tác: sáu bảng và cột mới biến mất, dữ liệu cũ còn; áp lại được.
            await migrator.MigrateAsync(BeforeReconstructions);
            Assert.Equal(0, await NewTables());
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE name = 'reconstruction_id' AND object_id = OBJECT_ID('heritage_models')"));
            Assert.Equal((1, 1), (await Count($"SELECT COUNT(*) AS [Value] FROM heritage_models"), await Count($"SELECT COUNT(*) AS [Value] FROM events")));
            await migrator.MigrateAsync();
            Assert.Equal(Tables.Length, await NewTables());
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
