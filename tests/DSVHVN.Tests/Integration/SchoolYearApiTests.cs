using System.Net;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Năm học qua HTTP: quản trị trường thêm, sửa, đóng, mở lại năm học của trường mình; giáo viên chỉ xem; năm học đã đóng không nhận lớp mới;
/// lớp chỉ gắn được năm học của trường mình.
/// </summary>
public sealed class SchoolYearApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Org = "/api/v1/org/school-years";
    private const string Tea = "/api/v1/teacher/school-years";
    private const string Classes = "/api/v1/teacher/classes";

    private readonly ClassroomClient _c = new(factory);
    private HttpClient Http => _c.Http;

    private Task<SchoolYearDto> CreateAsync(string orgAdmin, object body) =>
        DiscoveryTestKit.Expect(Http.PostAsync<SchoolYearDto>(Org, body, orgAdmin), HttpStatusCode.Created);

    private async Task<List<SchoolYearDto>> ListAsync(string url, string token) =>
        (await DiscoveryTestKit.Expect(Http.GetAsync<SchoolYearListDto>(url, token))).Items.ToList();

    [Fact]
    public async Task School_admin_adds_a_year_with_default_dates_and_the_name_and_dates_are_checked()
    {
        var school = await _c.SchoolAsync();

        var year = await CreateAsync(school.OrgAdminToken, new { name = " 2030-2031 " });
        Assert.Equal(("2030-2031", new DateOnly(2030, 9, 5), new DateOnly(2031, 5, 31), SchoolYearStatus.ACTIVE, 0),
            (year.Name, year.StartDate, year.EndDate, year.Status, year.ClassCount));
        var log = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditAction.SCHOOL_YEAR_CREATED && a.TargetId == year.Id));
        Assert.Equal(AuditTargets.SchoolYears, log.TargetType);

        var custom = await CreateAsync(school.OrgAdminToken, new { name = "2031-2032", startDate = "2031-08-20", endDate = "2032-06-15" });
        Assert.Equal((new DateOnly(2031, 8, 20), new DateOnly(2032, 6, 15)), (custom.StartDate, custom.EndDate));

        var dup = await DiscoveryTestKit.Fail(Http.PostAsync<object>(Org, new { name = "2030-2031" }, school.OrgAdminToken), HttpStatusCode.Conflict, MessageCodes.Duplicate);
        Assert.Equal("Năm học không hợp lệ: trường đã có năm học 2030-2031.", dup.Errors!["name"]);

        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (new { name = "" }, "name"),
                     (new { name = "2030-2032" }, "name"),
                     (new { name = "2031-2030" }, "name"),
                     (new { name = "2030/2031" }, "name"),
                     (new { name = "2033-2034", startDate = "2034-01-10" }, "startDate"),
                     (new { name = "2033-2034", endDate = "2033-12-31" }, "endDate"),
                 })
        {
            var (res, resp) = await Http.PostAsync<object>(Org, body, school.OrgAdminToken);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.True(resp.Errors!.ContainsKey(field), $"thiếu lỗi ở {field}");
        }
        var (badOrder, badOrderBody) = await Http.PostAsync<object>(Org, new { name = "2033-2034", startDate = "2033-12-01", endDate = "2033-11-30" }, school.OrgAdminToken);
        Assert.Equal(HttpStatusCode.BadRequest, badOrder.StatusCode);
        Assert.True(badOrderBody.Errors!.ContainsKey("endDate"));
    }

    [Fact]
    public async Task A_closed_year_refuses_new_classes_and_moving_classes_into_it_until_it_is_reopened()
    {
        var school = await _c.SchoolAsync();
        var open = await _c.CreateClassAsync(school.TeacherToken, "8A1");
        var year = await CreateAsync(school.OrgAdminToken, new { name = "2027-2028" });

        var closed = await DiscoveryTestKit.Expect(Http.PostAsync<SchoolYearDto>($"{Org}/{year.Id}/close", null, school.OrgAdminToken));
        Assert.Equal(SchoolYearStatus.CLOSED, closed.Status);
        Assert.Contains(await ListAsync($"{Tea}?status=CLOSED", school.TeacherToken), y => y.Id == year.Id);

        var refused = await DiscoveryTestKit.Fail(Http.PostAsync<object>(Classes, new { name = "9A", grade = 9, schoolYearId = year.Id }, school.TeacherToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.Blocked);
        Assert.Equal("Không thể tạo lớp. Năm học 2027-2028 đã đóng. Hãy chọn năm học đang mở hoặc nhờ quản trị trường mở lại năm học.", refused.Message);
        await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Classes}/{open.Id}", new { name = "8A1", grade = 8, schoolYearId = year.Id }, school.TeacherToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.Blocked);

        // Mở lại thì chuyển lớp sang được; đóng lại thì lớp đã ở năm học đó vẫn sửa được khi giữ nguyên năm học, nhưng không thêm lớp mới.
        await DiscoveryTestKit.Expect(Http.PostAsync<SchoolYearDto>($"{Org}/{year.Id}/reopen", null, school.OrgAdminToken));
        var moved = await DiscoveryTestKit.Expect(Http.PutAsync<ClassDto>($"{Classes}/{open.Id}", new { name = "8A1", grade = 8, schoolYearId = year.Id }, school.TeacherToken));
        Assert.Equal(("2027-2028", year.Id, SchoolYearStatus.ACTIVE), (moved.SchoolYear, moved.SchoolYearId, moved.SchoolYearStatus));
        await DiscoveryTestKit.Expect(Http.PostAsync<SchoolYearDto>($"{Org}/{year.Id}/close", null, school.OrgAdminToken));
        var renamed = await DiscoveryTestKit.Expect(Http.PutAsync<ClassDto>($"{Classes}/{open.Id}", new { name = "8A2", grade = 8, schoolYearId = year.Id }, school.TeacherToken));
        Assert.Equal(("8A2", SchoolYearStatus.CLOSED), (renamed.Name, renamed.SchoolYearStatus));

        var created = await DiscoveryTestKit.Fail(Http.PostAsync<object>(Classes, new { name = "9A", grade = 9, schoolYearId = year.Id }, school.TeacherToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.Blocked);
        Assert.NotNull(created.Message);
    }

    [Fact]
    public async Task A_year_with_classes_keeps_its_name_but_its_dates_can_change_and_the_class_count_is_per_audience()
    {
        var school = await _c.SchoolAsync();
        var (_, otherTeacher) = await _c.AnotherTeacherAsync(school);
        var year = await CreateAsync(school.OrgAdminToken, new { name = "2028-2029" });
        await DiscoveryTestKit.Expect(Http.PostAsync<ClassDto>(Classes, new { name = "6A", grade = 6, schoolYearId = year.Id }, school.TeacherToken), HttpStatusCode.Created);
        await DiscoveryTestKit.Expect(Http.PostAsync<ClassDto>(Classes, new { name = "7A", grade = 7, schoolYearId = year.Id }, otherTeacher), HttpStatusCode.Created);

        var blocked = await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Org}/{year.Id}", new { name = "2029-2030", startDate = "2029-09-05", endDate = "2030-05-31" }, school.OrgAdminToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.Blocked);
        Assert.Equal("Không thể đổi tên năm học. Năm học 2028-2029 đã có 2 lớp; chỉ sửa được ngày bắt đầu và ngày kết thúc.", blocked.Message);

        var edited = await DiscoveryTestKit.Expect(Http.PutAsync<SchoolYearDto>($"{Org}/{year.Id}",
            new { name = "2028-2029", startDate = "2028-09-01", endDate = "2029-05-25" }, school.OrgAdminToken));
        Assert.Equal((new DateOnly(2028, 9, 1), new DateOnly(2029, 5, 25), 2), (edited.StartDate, edited.EndDate, edited.ClassCount));

        Assert.Equal(2, (await ListAsync(Org, school.OrgAdminToken)).Single(y => y.Id == year.Id).ClassCount);
        Assert.Equal(1, (await ListAsync(Tea, school.TeacherToken)).Single(y => y.Id == year.Id).ClassCount);   // giáo viên chỉ đếm lớp của mình

        // Năm học chưa có lớp thì đổi tên được; trùng tên với năm học khác là 409.
        var empty = await CreateAsync(school.OrgAdminToken, new { name = "2040-2041" });
        var renamed = await DiscoveryTestKit.Expect(Http.PutAsync<SchoolYearDto>($"{Org}/{empty.Id}",
            new { name = "2041-2042", startDate = "2041-09-05", endDate = "2042-05-31" }, school.OrgAdminToken));
        Assert.Equal(("2041-2042", new DateOnly(2041, 9, 5)), (renamed.Name, renamed.StartDate));
        var (stale, staleBody) = await Http.PutAsync<object>($"{Org}/{empty.Id}", new { name = "2042-2043" }, school.OrgAdminToken);   // ngày cũ không nằm trong năm mới
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.True(staleBody.Errors!.ContainsKey("startDate"));
        await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Org}/{empty.Id}", new { name = "2028-2029", startDate = "2028-09-05", endDate = "2029-05-31" }, school.OrgAdminToken),
            HttpStatusCode.Conflict, MessageCodes.Duplicate);
    }

    [Fact]
    public async Task Each_school_only_sees_and_uses_its_own_years_and_only_the_school_admin_manages_them()
    {
        var school = await _c.SchoolAsync();
        var other = await _c.SchoolAsync();
        var admin = await _c.Platform.AdminTokenAsync();
        var theirs = await CreateAsync(other.OrgAdminToken, new { name = "2035-2036" });

        Assert.DoesNotContain(await ListAsync(Org, school.OrgAdminToken), y => y.Id == theirs.Id);
        Assert.DoesNotContain(await ListAsync(Tea, school.TeacherToken), y => y.Id == theirs.Id);
        await DiscoveryTestKit.Fail(Http.PutAsync<object>($"{Org}/{theirs.Id}", new { name = "2035-2036" }, school.OrgAdminToken), HttpStatusCode.NotFound, MessageCodes.Blocked);
        await DiscoveryTestKit.Fail(Http.PostAsync<object>($"{Org}/{theirs.Id}/close", null, school.OrgAdminToken), HttpStatusCode.NotFound, MessageCodes.Blocked);

        var (res, body) = await Http.PostAsync<object>(Classes, new { name = "8A", grade = 8, schoolYearId = theirs.Id }, school.TeacherToken);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("Năm học không hợp lệ: không phải năm học của trường bạn.", body.Errors!["schoolYearId"]);

        // Giáo viên chỉ xem; quản trị hệ thống không vào năm học của trường.
        await DiscoveryTestKit.Fail(Http.PostAsync<object>(Org, new { name = "2036-2037" }, school.TeacherToken), HttpStatusCode.Forbidden, MessageCodes.Forbidden);
        await DiscoveryTestKit.Fail(Http.GetAsync<object>(Org, admin), HttpStatusCode.Forbidden, MessageCodes.Forbidden);
        await DiscoveryTestKit.Fail(Http.GetAsync<object>(Tea, school.OrgAdminToken), HttpStatusCode.Forbidden, MessageCodes.Forbidden);
        var (anonymous, _) = await Http.GetAsync<object>(Tea);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
