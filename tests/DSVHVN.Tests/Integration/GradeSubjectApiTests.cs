using System.Net;
using DSVHVN.Application.Common;
using DSVHVN.Application.Curriculum;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Khối, môn học và môn của khối qua HTTP: quản trị hệ thống thêm, sửa, ngừng dùng môn học và gắn môn cho khối; danh mục khối - môn cho người của trường
/// chỉ có môn đang dùng; mỗi khối chỉ gắn một môn một lần; quyền theo vai trò.
/// </summary>
public sealed class GradeSubjectApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Grades = "/api/v1/grades";
    private const string Subjects = "/api/v1/admin/subjects";
    private const string Links = "/api/v1/admin/grade-subjects";

    private readonly ClassroomClient _c = new(factory);
    private HttpClient Http => _c.Http;

    private static string Unique() => Guid.NewGuid().ToString("N")[..8];

    private Task<AdminSubjectDto> CreateSubjectAsync(string admin, string name, int? sortOrder = null) =>
        DiscoveryTestKit.Expect(Http.PostAsync<AdminSubjectDto>(Subjects, new { name, sortOrder }, admin), HttpStatusCode.Created);

    private async Task<GradeCatalogDto> CatalogAsync(string token, bool includeInactive = false) =>
        await DiscoveryTestKit.Expect(Http.GetAsync<GradeCatalogDto>(includeInactive ? $"{Grades}?includeInactive=true" : Grades, token));

    [Fact]
    public async Task The_catalog_lists_all_twelve_grades_with_their_seeded_subjects_for_every_staff_role()
    {
        var school = await _c.SchoolAsync();
        var admin = await _c.Platform.AdminTokenAsync();

        foreach (var token in new[] { admin, school.OrgAdminToken, school.TeacherToken })
        {
            var catalog = await CatalogAsync(token);
            Assert.Equal(Enumerable.Range(1, 12), catalog.Items.Select(g => g.Id));
            Assert.Equal(("Khối 1", 1, "Cấp 1"), (catalog.Items[0].Name, catalog.Items[0].SchoolLevel, catalog.Items[0].SchoolLevelName));
            Assert.Equal(("Khối 12", 3), (catalog.Items[11].Name, catalog.Items[11].SchoolLevel));
            Assert.Contains(catalog.Items[0].Subjects, s => s.Id == 1 && s.SubjectName == "Tự nhiên và Xã hội");
            Assert.Contains(catalog.Items[6].Subjects, s => s.Id == 7 && s.SubjectName == "Lịch sử và Địa lí");
            Assert.Contains(catalog.Items[9].Subjects, s => s.Id == 10 && s.SubjectName == "Lịch sử");
        }

        // Học sinh và khách không xem danh mục; giáo viên không vào phần quản lý môn học.
        var (anonymous, _) = await Http.GetAsync<object>(Grades);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        foreach (var call in new Func<Task<(HttpResponseMessage, Envelope<object>)>>[]
                 {
                     () => Http.GetAsync<object>(Subjects, school.TeacherToken),
                     () => Http.PostAsync<object>(Subjects, new { name = "Môn " + Unique() }, school.OrgAdminToken),
                     () => Http.PostAsync<object>(Links, new { gradeId = 8, subjectId = 3 }, school.TeacherToken),
                     () => Http.PostAsync<object>($"{Links}/8/deactivate", null, school.OrgAdminToken),
                 })
        {
            var (res, _) = await call();
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }
    }

    [Fact]
    public async Task Admin_adds_and_edits_subjects_and_names_are_unique_ignoring_case_and_accents()
    {
        var admin = await AdminAsync();
        var name = "Giáo dục địa phương " + Unique();

        var subject = await CreateSubjectAsync(admin, "  " + name + " ");
        Assert.Equal((name, true, 0), (subject.Name, subject.IsActive, subject.TopicCount));
        Assert.True(subject.SortOrder > 30);   // mặc định đứng sau các môn đã có
        Assert.Empty(subject.Grades);
        Assert.Single(await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == AuditAction.SUBJECT_CREATED && a.TargetId == subject.Id && a.TargetType == AuditTargets.Subjects).ToListAsync()));

        var dup = await DiscoveryTestKit.Fail(Http.PostAsync<object>(Subjects, new { name = name.ToUpperInvariant().Replace("Á", "A") }, admin),
            HttpStatusCode.Conflict, MessageCodes.Duplicate);
        Assert.True(dup.Errors!.ContainsKey("name"));
        // Thông báo nêu tên môn đang có đúng như đã lưu, không phải chữ người dùng vừa gõ.
        Assert.Contains($"\"{name}\"", dup.Message);
        Assert.DoesNotContain(name.ToUpperInvariant(), dup.Message);
        var lichSu = await DiscoveryTestKit.Fail(Http.PostAsync<object>(Subjects, new { name = "lich su" }, admin), HttpStatusCode.Conflict, MessageCodes.Duplicate);
        Assert.Contains("\"Lịch sử\"", lichSu.Message);

        var (empty, emptyBody) = await Http.PostAsync<object>(Subjects, new { name = " " }, admin);
        Assert.Equal((HttpStatusCode.BadRequest, true), (empty.StatusCode, emptyBody.Errors!.ContainsKey("name")));
        var (tooLong, tooLongBody) = await Http.PostAsync<object>(Subjects, new { name = new string('a', 101) }, admin);
        Assert.Equal((HttpStatusCode.BadRequest, true), (tooLong.StatusCode, tooLongBody.Errors!.ContainsKey("name")));

        var renamed = await DiscoveryTestKit.Expect(Http.PutAsync<AdminSubjectDto>($"{Subjects}/{subject.Id}", new { name = name + " mới", sortOrder = 55 }, admin));
        Assert.Equal((name + " mới", 55), (renamed.Name, renamed.SortOrder));
        var kept = await DiscoveryTestKit.Expect(Http.PutAsync<AdminSubjectDto>($"{Subjects}/{subject.Id}", new { name = name + " mới" }, admin));
        Assert.Equal(55, kept.SortOrder);   // không gửi thứ tự thì giữ nguyên
        await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Subjects}/{subject.Id}", new { name = "Lịch sử" }, admin), HttpStatusCode.Conflict, MessageCodes.Duplicate);
        await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Subjects}/987654", new { name = "x" + Unique() }, admin), HttpStatusCode.NotFound, MessageCodes.Blocked);

        var list = await DiscoveryTestKit.Expect(Http.GetAsync<AdminSubjectListDto>(Subjects, admin));
        Assert.Contains(list.Items, s => s.Id == 3 && s.Name == "Lịch sử" && s.Grades.SequenceEqual([10, 11, 12]));
    }

    [Fact]
    public async Task A_grade_takes_a_subject_once_a_removed_link_comes_back_and_inactive_subjects_or_links_leave_the_catalog()
    {
        var admin = await AdminAsync();
        var school = await _c.SchoolAsync();
        var subject = await CreateSubjectAsync(admin, "Di sản địa phương " + Unique());

        var (created, createdBody) = await Http.PostAsync<GradeSubjectDto>(Links, new { gradeId = 8, subjectId = subject.Id }, admin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = createdBody.Data!;
        Assert.Equal((8, "Khối 8", subject.Id, subject.Name, true), (link.GradeId, link.GradeName, link.SubjectId, link.SubjectName, link.IsActive));
        Assert.Contains((await CatalogAsync(school.TeacherToken)).Items[7].Subjects, s => s.Id == link.Id);

        await DiscoveryTestKit.Fail(Http.PostAsync<object>(Links, new { gradeId = 8, subjectId = subject.Id }, admin), HttpStatusCode.Conflict, MessageCodes.Duplicate);

        // Bỏ môn khỏi khối: giáo viên không thấy, quản trị hệ thống xem được khi hỏi cả môn đã ngừng; gắn lại thì dùng lại dòng cũ (200).
        var removed = await DiscoveryTestKit.Expect(Http.PostAsync<GradeSubjectDto>($"{Links}/{link.Id}/deactivate", null, admin));
        Assert.False(removed.IsActive);
        Assert.DoesNotContain((await CatalogAsync(school.TeacherToken)).Items[7].Subjects, s => s.Id == link.Id);
        Assert.DoesNotContain((await CatalogAsync(school.TeacherToken, includeInactive: true)).Items[7].Subjects, s => s.Id == link.Id);
        Assert.Contains((await CatalogAsync(admin, includeInactive: true)).Items[7].Subjects, s => s.Id == link.Id && !s.IsActive);
        var (again, againBody) = await Http.PostAsync<GradeSubjectDto>(Links, new { gradeId = 8, subjectId = subject.Id }, admin);
        Assert.Equal((HttpStatusCode.OK, link.Id, true), (again.StatusCode, againBody.Data!.Id, againBody.Data.IsActive));

        // Ngừng dùng môn: môn rời danh mục của mọi khối, không gắn thêm khối được, liên kết không bật lại được cho tới khi dùng lại môn.
        await DiscoveryTestKit.Expect(Http.PostAsync<AdminSubjectDto>($"{Subjects}/{subject.Id}/deactivate", null, admin));
        Assert.DoesNotContain((await CatalogAsync(school.TeacherToken)).Items[7].Subjects, s => s.Id == link.Id);
        var (refused, refusedBody) = await Http.PostAsync<object>(Links, new { gradeId = 9, subjectId = subject.Id }, admin);
        Assert.Equal((HttpStatusCode.BadRequest, true), (refused.StatusCode, refusedBody.Errors!.ContainsKey("subjectId")));
        await DiscoveryTestKit.Expect(Http.PostAsync<GradeSubjectDto>($"{Links}/{link.Id}/deactivate", null, admin));
        var (blocked, _) = await Http.PostAsync<object>($"{Links}/{link.Id}/activate", null, admin);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        await DiscoveryTestKit.Expect(Http.PostAsync<AdminSubjectDto>($"{Subjects}/{subject.Id}/activate", null, admin));
        Assert.True((await DiscoveryTestKit.Expect(Http.PostAsync<GradeSubjectDto>($"{Links}/{link.Id}/activate", null, admin))).IsActive);

        // Mã lạ và giá trị sai.
        await DiscoveryTestKit.Fail(Http.PostAsync<object>(Links, new { gradeId = 8, subjectId = 987654 }, admin), HttpStatusCode.NotFound, MessageCodes.Blocked);
        await DiscoveryTestKit.Fail(Http.PostAsync<object>($"{Links}/987654/deactivate", null, admin), HttpStatusCode.NotFound, MessageCodes.Blocked);
        foreach (var (body, field) in new (object, string)[] { (new { gradeId = 13, subjectId = subject.Id }, "gradeId"), (new { subjectId = subject.Id }, "gradeId"), (new { gradeId = 8 }, "subjectId") })
        {
            var (res, resp) = await Http.PostAsync<object>(Links, body, admin);
            Assert.Equal((HttpStatusCode.BadRequest, true), (res.StatusCode, resp.Errors!.ContainsKey(field)));
        }

        var actions = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.TargetType == AuditTargets.GradeSubjects && a.TargetId == link.Id).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());
        Assert.Equal([AuditAction.GRADE_SUBJECT_ADDED, AuditAction.GRADE_SUBJECT_DEACTIVATED, AuditAction.GRADE_SUBJECT_ACTIVATED,
            AuditAction.GRADE_SUBJECT_DEACTIVATED, AuditAction.GRADE_SUBJECT_ACTIVATED], actions);
    }

    [Fact]
    public async Task Topics_choose_a_grade_subject_and_keep_returning_its_subject_and_grade()
    {
        var admin = await AdminAsync();
        var subject = await CreateSubjectAsync(admin, "Lịch sử địa phương " + Unique());
        var (_, linkBody) = await Http.PostAsync<GradeSubjectDto>(Links, new { gradeId = 11, subjectId = subject.Id }, admin);
        var link = linkBody.Data!;

        var topic = await DiscoveryTestKit.Expect(Http.PostAsync<AdminCurriculumTopicDto>("/api/v1/admin/curriculum-topics",
            new { gradeSubjectId = link.Id, groupTitle = "Nhóm", title = "Chủ đề " + Unique(), localProvince = true, sortOrder = 1 }, admin), HttpStatusCode.Created);
        Assert.Equal((link.Id, 11, subject.Name), (topic.GradeSubjectId, topic.Grade, topic.Subject));
        var filtered = await DiscoveryTestKit.Expect(Http.GetAsync<AdminCurriculumTopicListDto>($"/api/v1/admin/curriculum-topics?gradeSubjectId={link.Id}", admin));
        Assert.Equal([topic.Id], filtered.Items.Select(t => t.Id));
        Assert.Equal(1, (await CatalogAsync(admin)).Items[10].Subjects.Single(s => s.Id == link.Id).TopicCount);

        // Môn của khối đã bỏ không nhận chủ đề mới.
        await DiscoveryTestKit.Expect(Http.PostAsync<GradeSubjectDto>($"{Links}/{link.Id}/deactivate", null, admin));
        var (res, body) = await Http.PostAsync<object>("/api/v1/admin/curriculum-topics",
            new { gradeSubjectId = link.Id, groupTitle = "Nhóm", title = "Chủ đề " + Unique(), localProvince = true, sortOrder = 2 }, admin);
        Assert.Equal((HttpStatusCode.BadRequest, true), (res.StatusCode, body.Errors!.ContainsKey("gradeSubjectId")));
    }

    private Task<string> AdminAsync() => _c.Platform.AdminTokenAsync();
}
