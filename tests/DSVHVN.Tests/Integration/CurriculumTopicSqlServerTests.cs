using System.Net;
using System.Text.Json;
using DSVHVN.Application.Common;
using DSVHVN.Application.Curriculum;
using DSVHVN.Application.Lessons;
using DSVHVN.Infrastructure.Persistence;
using DSVHVN.Tests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Chủ đề chương trình trên SQL Server LocalDB (database tạm tạo bằng migration, tự xóa khi xong): dữ liệu nạp sẵn đủ 10 chủ đề lớp 10 (chủ đề lớp 4, 5 đã bỏ), hai bảng với CHECK,
/// UNIQUE theo collation tiếng Việt, khóa ngoại và mặc định đúng thiết kế, truy vấn của bài học, thư viện bài mẫu và chi tiết di sản dịch được sang SQL; migration nối liên kết theo slug
/// khi CSDL đã có di sản; migration bỏ chủ đề tiểu học chỉ xóa chủ đề khối 1-5 cùng liên kết và hoàn tác được.
/// </summary>
public sealed class CurriculumTopicSqlServerTests(SqlServerApiFactory factory) : IClassFixture<SqlServerApiFactory>, IAsyncLifetime
{
    private const string Adm = "/api/v1/admin/curriculum-topics";
    private const string Tea = "/api/v1/teacher/curriculum-topics";
    private const string PreviousMigration = "20261110165816_ThemThuVienBaiMauVaVietLaiMotPhan";
    private const string BeforeDroppingPrimaryTopics = "20261128154848_ThemPhanDuocDocCuaThuyetMinh";
    private const string DroppingPrimaryTopics = "20261208040444_BoChuDeChuongTrinhTieuHoc";

    private readonly LessonTestKit _l = new(factory);
    private HttpClient Http => _l.Http;

    public Task InitializeAsync()
    {
        factory.Ai.Reset();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<List<T>> SqlAsync<T>(FormattableString sql) => factory.WithDbAsync(db => db.Database.SqlQuery<T>(sql).ToListAsync());

    private async Task Fails(FormattableString sql, string constraint)
    {
        var ex = await Assert.ThrowsAsync<SqlException>(() => factory.WithDbAsync(db => db.Database.ExecuteSqlAsync(sql)));
        Assert.Contains(constraint, ex.Message);
    }

    private static string SeedFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "seed-data", "chu-de-chuong-trinh.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("Không thấy seed-data/chu-de-chuong-trinh.json.");
    }

    private sealed record SeedTopic(string Subject, int Grade, string Group, string Title, int SortOrder, bool LocalProvince, string[] HeritageSlugs);

    private static List<SeedTopic> ReadSeed()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(SeedFile()));
        return doc.RootElement.GetProperty("topics").EnumerateArray().Select(t => new SeedTopic(
            t.GetProperty("subject").GetString()!, t.GetProperty("grade").GetInt32(), t.GetProperty("group").GetString()!, t.GetProperty("title").GetString()!,
            t.GetProperty("sortOrder").GetInt32(), t.GetProperty("localProvince").GetBoolean(),
            t.GetProperty("heritageSlugs").EnumerateArray().Select(s => s.GetString()!).ToArray())).ToList();
    }

    [LocalDbFact]
    public async Task The_tables_have_the_columns_unique_key_defaults_foreign_keys_and_the_cascade_from_topic_to_links()
    {
        _ = factory.Server;

        Assert.Equal(
        [
            "created_at datetime2 NULL", "description nvarchar(1000) NULL", "grade_subject_id int NOT NULL", "group_title nvarchar(255) NOT NULL", "id int NOT NULL",
            "is_active bit NOT NULL", "local_province bit NOT NULL", "sort_order int NOT NULL", "source_url nvarchar(500) NULL",
            "title nvarchar(255) NOT NULL", "updated_at datetime2 NULL",
        ], await SqlAsync<string>($"""
            SELECT c.name + ' ' + TYPE_NAME(c.user_type_id) + CASE WHEN TYPE_NAME(c.user_type_id) = 'nvarchar' THEN '(' + CAST(c.max_length / 2 AS varchar(10)) + ')' ELSE '' END
                   + CASE WHEN c.is_nullable = 1 THEN ' NULL' ELSE ' NOT NULL' END AS [Value]
            FROM sys.columns c WHERE c.object_id = OBJECT_ID('curriculum_topics') ORDER BY c.name
            """));
        Assert.Equal(["heritage_id bigint NOT NULL", "topic_id int NOT NULL"], await SqlAsync<string>($"""
            SELECT c.name + ' ' + TYPE_NAME(c.user_type_id) + CASE WHEN c.is_nullable = 1 THEN ' NULL' ELSE ' NOT NULL' END AS [Value]
            FROM sys.columns c WHERE c.object_id = OBJECT_ID('heritage_curriculum_topics') ORDER BY c.name
            """));

        Assert.Equal(["fk_heritage_curriculum_topics_heritage_id -> heritages NO_ACTION", "fk_heritage_curriculum_topics_topic_id -> curriculum_topics CASCADE"],
            await SqlAsync<string>($"""
                SELECT fk.name + ' -> ' + OBJECT_NAME(fk.referenced_object_id) + ' ' + fk.delete_referential_action_desc COLLATE DATABASE_DEFAULT AS [Value]
                FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID('heritage_curriculum_topics') ORDER BY fk.name
                """));
        Assert.Equal(["fk_curriculum_topics_grade_subject_id -> grade_subjects NO_ACTION"], await SqlAsync<string>($"""
            SELECT fk.name + ' -> ' + OBJECT_NAME(fk.referenced_object_id) + ' ' + fk.delete_referential_action_desc COLLATE DATABASE_DEFAULT AS [Value]
            FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID('curriculum_topics') ORDER BY fk.name
            """));
        Assert.Empty(await SqlAsync<string>($"SELECT name AS [Value] FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('curriculum_topics')"));
        Assert.Equal(["grade_subject_id", "group_title", "title"], await SqlAsync<string>($"""
            SELECT c.name AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.name = 'UX_curriculum_topics_grade_subject_group_title' AND i.is_unique = 1 AND i.has_filter = 0 ORDER BY ic.key_ordinal
            """));
        Assert.Equal(["((0))", "((1))"], (await SqlAsync<string>($"""
            SELECT dc.definition AS [Value] FROM sys.default_constraints dc WHERE dc.parent_object_id = OBJECT_ID('curriculum_topics')
            """)).Order().ToList());   // is_active mặc định 1, local_province mặc định 0

        // Mặc định của cột bit, khóa ngoại tới môn của khối, UNIQUE không phân biệt hoa thường theo collation Vietnamese_CI_AI.
        // Môn nạp sẵn của khối 8 có mã 8, của khối 9 có mã 9.
        var tag = Guid.NewGuid().ToString("N")[..8];
        var group = "Nhóm thử " + tag;
        await factory.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO curriculum_topics (grade_subject_id, group_title, title, sort_order) VALUES (8, {group}, N'Nội dung thử', 1)"));
        var row = (await SqlAsync<string>($"SELECT CAST(local_province AS varchar(1)) + CAST(is_active AS varchar(1)) AS [Value] FROM curriculum_topics WHERE group_title = {group}")).Single();
        Assert.Equal("01", row);
        await Fails($"INSERT INTO curriculum_topics (grade_subject_id, group_title, title, sort_order) VALUES (987654, {group}, N'Chủ đề', 1)",
            "fk_curriculum_topics_grade_subject_id");
        await Fails($"INSERT INTO curriculum_topics (grade_subject_id, group_title, title, sort_order) VALUES (8, {group.ToUpper()}, N'NỘI DUNG THỬ', 2)",
            "UX_curriculum_topics_grade_subject_group_title");
        await factory.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO curriculum_topics (grade_subject_id, group_title, title, sort_order) VALUES (9, {group}, N'Nội dung thử', 1)"));   // môn của khối khác: không trùng

        // Liên kết: khóa ngoại tới di sản chặn mã lạ, khóa chính chặn trùng, xóa chủ đề xóa liên kết theo.
        var topicId = (await SqlAsync<int>($"SELECT id AS [Value] FROM curriculum_topics WHERE group_title = {group} AND grade_subject_id = 8")).Single();
        var heritage = await _l.HeritageAsync("Di sản ràng buộc chủ đề");
        await Fails($"INSERT INTO heritage_curriculum_topics (heritage_id, topic_id) VALUES (987654321, {topicId})", "fk_heritage_curriculum_topics_heritage_id");
        await Fails($"INSERT INTO heritage_curriculum_topics (heritage_id, topic_id) VALUES ({heritage.Id}, 987654321)", "fk_heritage_curriculum_topics_topic_id");
        await factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"INSERT INTO heritage_curriculum_topics (heritage_id, topic_id) VALUES ({heritage.Id}, {topicId})"));
        await Fails($"INSERT INTO heritage_curriculum_topics (heritage_id, topic_id) VALUES ({heritage.Id}, {topicId})", "PK_heritage_curriculum_topics");
        await factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"DELETE FROM curriculum_topics WHERE id = {topicId}"));
        Assert.Equal(0, (await SqlAsync<int>($"SELECT COUNT(*) AS [Value] FROM heritage_curriculum_topics WHERE topic_id = {topicId}")).Single());
    }

    [LocalDbFact]
    public async Task The_database_is_seeded_with_exactly_the_10_programme_topics_of_grade_10_and_no_links_when_no_heritage_matches_yet()
    {
        _ = factory.Server;
        var seed = ReadSeed();

        // Dữ liệu nạp sẵn sau khi bỏ chủ đề tiểu học (chỉ khối 10; các kiểm thử khác của lớp chỉ thêm chủ đề khối 8 và 9): có created_at, mọi dòng đang dùng.
        var rows = (await factory.WithDbAsync(db => db.CurriculumTopics.AsNoTracking().Include(t => t.GradeSubject).ThenInclude(gs => gs!.Subject)
                .Where(t => t.GradeSubject!.GradeId < 8 || t.GradeSubject.GradeId == 10).OrderBy(t => t.Id).ToListAsync()))
            .Select(t => new { t.IsActive, t.CreatedAt, Grade = t.GradeSubject!.GradeId, Subject = t.GradeSubject.Subject!.Name, t.GroupTitle, t.Title, t.SortOrder, t.LocalProvince })
            .ToList();
        Assert.Equal(10, seed.Count);
        Assert.Equal(10, rows.Count);
        Assert.All(rows, r => Assert.True(r.IsActive));
        Assert.All(rows, r => Assert.NotNull(r.CreatedAt));
        Assert.Equal(seed.Select(s => $"{s.Grade}|{s.Subject}|{s.Group}|{s.Title}|{s.SortOrder}|{s.LocalProvince}").Order(StringComparer.Ordinal).ToList(),
            rows.Select(r => $"{r.Grade}|{r.Subject}|{r.GroupTitle}|{r.Title}|{r.SortOrder}|{r.LocalProvince}").Order(StringComparer.Ordinal).ToList());
        Assert.Equal(new[] { 10 }, rows.Select(r => (int)r.Grade).Distinct().Order().ToArray());
        Assert.Equal(new[] { "Lịch sử" }, rows.Select(r => r.Subject).Distinct().Order().ToArray());
        Assert.Equal(0, rows.Count(r => r.LocalProvince));   // hai chủ đề "Địa phương em" là của lớp 4 nên đã bỏ

        // CSDL tạm của kiểm thử không có di sản trùng slug lúc chạy migration nên chưa có liên kết nào từ migration.
        var links = await factory.WithDbAsync(db => db.HeritageCurriculumTopics.CountAsync(l => l.Topic!.GradeSubject!.GradeId < 8 || l.Topic.GradeSubject.GradeId == 10));
        Assert.Equal(0, links);

        // Giáo viên thấy 10 chủ đề lớp 10 theo thứ tự chương trình, khối 4, 5 không còn chủ đề; quản trị hệ thống thấy cùng danh sách.
        var school = await _l.Classroom.SchoolAsync();
        var admin = await _l.Discovery.Api.AdminTokenAsync();
        var teacherGrades = new Dictionary<int, int>();
        foreach (var grade in new[] { 10 })
        {
            var items = (await DiscoveryTestKit.Expect(Http.GetAsync<TeacherCurriculumTopicListDto>($"{Tea}?grade={grade}", school.TeacherToken))).Items;
            teacherGrades[grade] = items.Count;
            Assert.Equal(seed.Where(s => s.Grade == grade).OrderBy(s => s.SortOrder).Select(s => s.Title).ToList(), items.Select(i => i.Title).ToList());   // thứ tự chương trình
            var adminItems = (await DiscoveryTestKit.Expect(Http.GetAsync<AdminCurriculumTopicListDto>($"{Adm}?grade={grade}", admin))).Items;
            Assert.Equal(items.Select(i => i.Id).ToList(), adminItems.Select(i => i.Id).ToList());
        }
        Assert.Equal(seed.GroupBy(s => s.Grade).ToDictionary(g => g.Key, g => g.Count()), teacherGrades);
        foreach (var grade in new[] { 4, 5 })
            Assert.Empty((await DiscoveryTestKit.Expect(Http.GetAsync<TeacherCurriculumTopicListDto>($"{Tea}?grade={grade}", school.TeacherToken))).Items);
    }

    [LocalDbFact]
    public async Task The_migration_links_topics_to_heritages_by_slug_and_skips_slugs_that_are_not_in_the_database()
    {
        var seed = ReadSeed();
        var withHeritages = seed.Where(s => s.HeritageSlugs.Length > 0).ToList();
        var present = withHeritages.SelectMany(s => s.HeritageSlugs).Distinct().Take(6).ToList();   // chỉ một phần di sản có sẵn trong CSDL
        Assert.True(present.Count == 6);

        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using (var db = new AppDbContext(options, TimeProvider.System))
            {
                // CSDL đã có các migration trước và đã có vài di sản (như máy chủ thật) rồi mới áp migration chủ đề chương trình.
                await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
                foreach (var slug in present)
                    await db.Database.ExecuteSqlAsync($"INSERT INTO heritages (name, slug, status) VALUES ({"Di sản " + slug}, {slug}, 'PUBLISHED')");
                await db.GetService<IMigrator>().MigrateAsync();
            }

            await using var check = new AppDbContext(options, TimeProvider.System);
            Assert.Equal(seed.Count, await check.CurriculumTopics.CountAsync());
            var expected = seed.SelectMany(s => s.HeritageSlugs.Distinct().Where(present.Contains).Select(slug => $"{s.Grade}|{s.Subject}|{s.Group}|{s.Title}|{slug}"))
                .Order(StringComparer.Ordinal).ToList();
            var actual = (await check.HeritageCurriculumTopics.AsNoTracking()
                    .Select(l => new { Grade = l.Topic!.GradeSubject!.GradeId, Subject = l.Topic.GradeSubject.Subject!.Name, l.Topic.GroupTitle, l.Topic.Title, l.Heritage!.Slug })
                    .ToListAsync())
                .Select(x => $"{x.Grade}|{x.Subject}|{x.GroupTitle}|{x.Title}|{x.Slug}")
                .Order(StringComparer.Ordinal).ToList();
            Assert.NotEmpty(expected);
            Assert.Equal(expected, actual);

            // Hai chủ đề "Địa phương em" không có liên kết nào.
            Assert.Equal(0, await check.HeritageCurriculumTopics.CountAsync(l => l.Topic!.LocalProvince));

            // Hoàn tác migration xóa sạch hai bảng; áp lại thì nạp lại đủ.
            await check.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            Assert.Equal(0, await check.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name LIKE '%curriculum%'").SingleAsync());
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }

    [LocalDbFact]
    public async Task Dropping_the_primary_topics_deletes_only_grades_4_and_5_with_their_links_and_rolling_back_restores_all_40()
    {
        var seed = ReadSeed();
        // Hồ Hoàn Kiếm chỉ có ở chủ đề lớp 4; Cổ Loa có ở cả lớp 4 và lớp 10.
        string[] slugs = ["ho-hoan-kiem-va-den-ngoc-son", "co-loa"];

        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using (var db = new AppDbContext(options, TimeProvider.System))
            {
                await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
                foreach (var slug in slugs)
                    await db.Database.ExecuteSqlAsync($"INSERT INTO heritages (name, slug, status) VALUES ({"Di sản " + slug}, {slug}, 'PUBLISHED')");
                await db.GetService<IMigrator>().MigrateAsync(BeforeDroppingPrimaryTopics);
            }

            await using var check = new AppDbContext(options, TimeProvider.System);
            async Task<int> Count(FormattableString sql) => await check.Database.SqlQuery<int>(sql).SingleAsync();

            // Lược đồ lúc này còn cột khối, môn của chủ đề nên chỉ đọc bằng câu SQL.
            FormattableString primaryLinksSql =
                $"SELECT COUNT(*) AS [Value] FROM heritage_curriculum_topics l JOIN curriculum_topics t ON t.id = l.topic_id WHERE t.grade < 6";
            Task<int> Links(string slug) => Count($"SELECT COUNT(*) AS [Value] FROM heritage_curriculum_topics l JOIN heritages h ON h.id = l.heritage_id WHERE h.slug = {slug}");

            // Trước migration: 40 chủ đề (30 của lớp 4, 5), Hồ Hoàn Kiếm gắn với chủ đề lớp 4.
            Assert.Equal(40, await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics"));
            Assert.Equal(30, await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics WHERE grade < 6"));
            var primaryLinks = await Count(primaryLinksSql);
            Assert.True(primaryLinks > 0);
            Assert.True(await Links("ho-hoan-kiem-va-den-ngoc-son") > 0);

            await check.GetService<IMigrator>().MigrateAsync(DroppingPrimaryTopics);

            // Sau migration: chỉ còn đúng các chủ đề của tệp dữ liệu (lớp 10), liên kết của chủ đề tiểu học xóa theo, liên kết lớp 10 của Cổ Loa giữ nguyên.
            var rows = await check.Database.SqlQuery<string>($"SELECT CAST(grade AS varchar(3)) + '|' + title AS [Value] FROM curriculum_topics").ToListAsync();
            Assert.Equal(seed.Select(s => $"{s.Grade}|{s.Title}").Order(StringComparer.Ordinal), rows.Order(StringComparer.Ordinal));
            Assert.Equal(0, await Links("ho-hoan-kiem-va-den-ngoc-son"));
            Assert.Equal(seed.Count(s => s.HeritageSlugs.Contains("co-loa")), await Links("co-loa"));
            Assert.Equal(0, await Count($"SELECT COUNT(*) AS [Value] FROM heritage_curriculum_topics l LEFT JOIN curriculum_topics t ON t.id = l.topic_id WHERE t.id IS NULL"));
            Assert.Equal("([grade]>=(6) AND [grade]<=(12))",
                await check.Database.SqlQuery<string>($"SELECT definition AS [Value] FROM sys.check_constraints WHERE name = 'CK_curriculum_topics_grade'").SingleAsync());

            // Hoàn tác: nạp lại đủ 40 chủ đề và liên kết của chủ đề tiểu học, ràng buộc khối về 1-12.
            await check.GetService<IMigrator>().MigrateAsync(BeforeDroppingPrimaryTopics);
            Assert.Equal(40, await Count($"SELECT COUNT(*) AS [Value] FROM curriculum_topics"));
            Assert.Equal(primaryLinks, await Count(primaryLinksSql));
            Assert.Equal("([grade]>=(1) AND [grade]<=(12))",
                await check.Database.SqlQuery<string>($"SELECT definition AS [Value] FROM sys.check_constraints WHERE name = 'CK_curriculum_topics_grade'").SingleAsync());
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }

    [LocalDbFact]
    public async Task The_lesson_library_and_heritage_queries_with_topics_run_on_sql_server()
    {
        var admin = await _l.Discovery.Api.AdminTokenAsync();
        var (school, schoolClass) = await _l.SchoolWithClassAsync(2);   // lớp khối 8
        var heritage = await _l.HeritageAsync("Di sản chủ đề SQL", events: 3);
        var other = await _l.HeritageAsync("Di sản chủ đề SQL khác");
        var tag = Guid.NewGuid().ToString("N")[..8];

        async Task<AdminCurriculumTopicDto> Create(int grade, string title, int order) => await DiscoveryTestKit.Expect(Http.PostAsync<AdminCurriculumTopicDto>(Adm,
            new
            {
                gradeSubjectId = await factory.WithDbAsync(db => TestGradeSubjects.IdAsync(db, grade, "Lịch sử")), groupTitle = "Nhóm " + tag, title,
                description = (string?)null, localProvince = false, sortOrder = order, sourceUrl = (string?)null,
            }, admin),
            HttpStatusCode.Created);
        var topic = await Create(8, "Chủ đề SQL " + tag, 1);
        var sameKeyOtherCase = await Http.PostAsync<object>(Adm,
            new { gradeSubjectId = topic.GradeSubjectId, groupTitle = "NHÓM " + tag, title = "CHỦ ĐỀ SQL " + tag, localProvince = false, sortOrder = 2 }, admin);
        Assert.Equal(HttpStatusCode.Conflict, sameKeyOtherCase.Response.StatusCode);   // kiểm trùng ở dịch vụ, cùng kết quả như SQLite
        var otherGrade = await Create(9, "Chủ đề SQL " + tag, 1);

        foreach (var (id, ids) in new[] { (topic.Id, new[] { heritage.Id }), (otherGrade.Id, new[] { heritage.Id, other.Id }) })
            await DiscoveryTestKit.Expect(Http.PutAsync<AdminCurriculumTopicHeritagesDto>($"{Adm}/{id}/heritages", new { heritageIds = ids }, admin));

        // Bài học: chỉ chủ đề cùng khối.
        var lesson = await _l.PublishedLessonAsync(school.TeacherToken, schoolClass.Id, [heritage.Id], "Bài chủ đề SQL " + tag);
        Assert.Equal([topic.Id], (await _l.GetAsync(school.TeacherToken, lesson.Id)).CurriculumTopics!.Select(t => t.Id).ToArray());

        // Thư viện: lọc theo chủ đề và nhãn chủ đề trên thẻ.
        await DiscoveryTestKit.Expect(Http.PostAsync<LessonSampleResultDto>($"{LessonTestKit.Teacher}/{lesson.Id}/sample-request", null, school.TeacherToken));
        await DiscoveryTestKit.Expect(Http.PostAsync<AdminLessonLibraryResultDto>($"/api/v1/admin/lesson-library/{lesson.Id}/approve", null, admin));
        var viewer = await _l.Classroom.SchoolAsync();
        var library = await DiscoveryTestKit.Expect(Http.GetAsync<PagedResult<LessonLibraryItemDto>>($"/api/v1/teacher/lesson-library?topicId={topic.Id}", viewer.TeacherToken));
        var card = Assert.Single(library.Items);
        Assert.Equal(lesson.Id, card.Id);
        Assert.Equal([topic.Id], card.CurriculumTopics!.Select(t => t.Id).ToArray());
        Assert.Empty((await DiscoveryTestKit.Expect(Http.GetAsync<PagedResult<LessonLibraryItemDto>>($"/api/v1/teacher/lesson-library?topicId={otherGrade.Id}", viewer.TeacherToken))).Items);

        // Danh sách của giáo viên đếm di sản đang xuất bản; di sản đã ẩn không tính.
        await _l.ArchiveHeritageAsync(other.Id);
        var teacherItems = (await DiscoveryTestKit.Expect(Http.GetAsync<TeacherCurriculumTopicListDto>($"{Tea}?grade=9", viewer.TeacherToken))).Items;
        Assert.Equal(1, teacherItems.Single(t => t.Id == otherGrade.Id).HeritageCount);
        Assert.Equal(2, (await DiscoveryTestKit.Expect(Http.GetAsync<AdminCurriculumTopicListDto>($"{Adm}?grade=9", admin))).Items.Single(t => t.Id == otherGrade.Id).HeritageCount);

        // Chi tiết di sản của quản trị có chủ đề.
        Assert.Equal([topic.Id, otherGrade.Id], (await _l.HeritageOnlyAsync(heritage.Id)).CurriculumTopics!.Select(t => t.Id).ToArray());

        // Nhật ký thao tác ghi đủ các mã mới.
        var actions = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.TargetId == topic.Id && a.TargetType == "curriculum_topics")
            .Select(a => a.Action.ToString()).ToListAsync());
        Assert.Contains("CURRICULUM_TOPIC_CREATED", actions);
        Assert.Contains("CURRICULUM_TOPIC_HERITAGES_CHANGED", actions);
    }
}
