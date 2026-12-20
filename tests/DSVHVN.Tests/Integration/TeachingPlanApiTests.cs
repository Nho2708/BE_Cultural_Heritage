using System.Net;
using DSVHVN.Application.Attempts;
using DSVHVN.Application.Lessons;
using DSVHVN.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Bài học viết một lần cho môn của khối rồi giao cho nhiều lớp qua API: mỗi lớp một mã riêng, chỉ giao bài đã xuất bản cho lớp cùng khối mình đang dạy,
/// kế hoạch dạy học có thứ tự, bài khóa tới khi học xong bài trước, bài chưa tới giờ mở, rút bài khỏi lớp không làm mất kết quả.
/// </summary>
public sealed class TeachingPlanApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly LessonTestKit _k = new(factory);
    private HttpClient Http => _k.Http;
    private const string T = LessonTestKit.Teacher;
    private const string Plans = "/api/v1/teacher/teaching-plans";
    private const string Assignments = "/api/v1/teacher/lesson-assignments";

    /// <summary>Bài đã soạn bằng AI và xuất bản cho môn nạp sẵn của khối, chưa giao lớp nào.</summary>
    private async Task<LessonDetailDto> PublishedUnassignedAsync(string token, int grade, long heritageId, string title)
    {
        var lesson = await _k.CreateUnassignedAsync(token, grade, [heritageId], title);
        await _k.SaveDraftAsync(token, lesson.Id, await _k.ComposeAsync(token, lesson.Id));
        var published = await _k.PublishAsync(token, lesson.Id);
        Assert.Equal((false, null), (published.CodeCreated, published.AccessCode));
        Assert.Contains("Giao cho lớp", published.Message);
        return published.Lesson;
    }

    [Fact]
    public async Task One_lesson_is_assigned_to_several_classes_of_the_grade_and_each_class_opens_it_with_its_own_code()
    {
        var school = await _k.Classroom.SchoolAsync();
        var token = school.TeacherToken;
        var a1 = await _k.Classroom.CreateClassAsync(token, "8A1", 8);
        var a2 = await _k.Classroom.CreateClassAsync(token, "8A2", 8);
        var h = await _k.HeritageAsync("Hoàng thành", events: 3);
        var lesson = await PublishedUnassignedAsync(token, 8, h.Id, "Thăng Long ngàn năm");

        var result = await _k.AssignAsync(token, lesson.Id, a1.Id, a2.Id);
        Assert.Equal(2, result.Assigned.Count);
        var codes = result.Assigned.ToDictionary(a => a.ClassId, a => a.AccessCode!);
        Assert.NotEqual(codes[a1.Id], codes[a2.Id]);
        Assert.All(codes.Values, c => Assert.Matches("^BH[2-9A-HJ-NP-Z]{6}$", c));
        Assert.Equal($"Đã giao bài cho 2 lớp. Mã bài học của lớp 8A1: {codes[a1.Id]}. Mã bài học của lớp 8A2: {codes[a2.Id]}.", result.Message);

        // Giao lại cho lớp đã có: bỏ qua, không sinh mã mới.
        var again = await _k.AssignAsync(token, lesson.Id, a1.Id);
        Assert.Empty(again.Assigned);
        Assert.Equal(2, again.Assignments.Count);

        // Chi tiết và danh sách bài của giáo viên liệt kê các lớp đã giao kèm mã; bài nằm trong kế hoạch của năm học và môn của khối.
        var detail = await _k.GetAsync(token, lesson.Id);
        Assert.Equal(((long?)null, 2), (detail.ClassId, detail.Assignments!.Count));
        var list = await DiscoveryTestKit.Expect(Http.GetAsync<LessonPageDto>($"{T}?classId={a2.Id}", token));
        Assert.Equal(codes[a2.Id], Assert.Single(list.Items).Assignments!.Single(x => x.ClassId == a2.Id).AccessCode);
        var plan = await DiscoveryTestKit.Expect(Http.GetAsync<TeachingPlanDto>($"{Plans}/find?schoolYearId={a1.SchoolYearId}&gradeSubjectId=8", token));
        Assert.Equal([lesson.Id], plan.Lessons.Select(l => l.LessonId));
        Assert.True(plan.CanEdit);

        // Học sinh mỗi lớp mở bằng mã của lớp mình; mã của lớp khác như không có.
        var s1 = await _k.StudentTokenAsync(token, a1.Id, "Nguyễn Văn An");
        var s2 = await _k.StudentTokenAsync(token, a2.Id, "Trần Thị Bình");
        var opened = await DiscoveryTestKit.Expect(_k.OpenAsync(s1, codes[a1.Id]));
        Assert.Equal((lesson.Id, codes[a1.Id]), (opened.Id, opened.AccessCode));
        Assert.NotNull(opened.AssignedLessonId);
        await DiscoveryTestKit.Expect(_k.OpenAsync(s2, codes[a2.Id]));
        var (wrong, wrongBody) = await _k.OpenAsync(s1, codes[a2.Id]);
        Assert.Equal((HttpStatusCode.NotFound, "LESSON_CODE_INVALID"), (wrong.StatusCode, wrongBody.ErrorCode));
    }

    [Fact]
    public async Task Only_a_published_lesson_goes_to_classes_of_its_grade_that_the_teacher_teaches()
    {
        var school = await _k.Classroom.SchoolAsync();
        var token = school.TeacherToken;
        var mine = await _k.Classroom.CreateClassAsync(token, "8A1", 8);
        var ninth = await _k.Classroom.CreateClassAsync(token, "9A1", 9);
        var (_, otherToken) = await _k.Classroom.AnotherTeacherAsync(school);
        var colleagues = await _k.Classroom.CreateClassAsync(otherToken, "8A5", 8);
        var otherSchool = await _k.Classroom.SchoolAsync();
        var elsewhere = await _k.Classroom.CreateClassAsync(otherSchool.TeacherToken, "8B1", 8);
        var h = await _k.HeritageAsync("Văn Miếu", events: 3);

        var draft = await _k.CreateUnassignedAsync(token, 8, [h.Id], "Bài còn nháp");
        var (res, body) = await Http.PostAsync<object>($"{T}/{draft.Id}/assignments", new { classIds = new[] { mine.Id } }, token);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "BLOCKED"), (res.StatusCode, body.ErrorCode));
        Assert.Contains("Chỉ giao được bài học đã xuất bản.", body.Message);

        var lesson = await PublishedUnassignedAsync(token, 8, h.Id, "Bài đã xuất bản");
        async Task<string> RefusedAsync(object request)
        {
            var (r, b) = await Http.PostAsync<object>($"{T}/{lesson.Id}/assignments", request, token);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return b.Errors!.Values.First();
        }

        Assert.Contains("lớp 9A1 thuộc khối 9, khác khối 8 của bài", await RefusedAsync(new { classIds = new[] { ninth.Id } }));
        Assert.Contains("lớp 8A5 không phải lớp bạn chủ nhiệm hoặc được phân công dạy môn", await RefusedAsync(new { classIds = new[] { colleagues.Id } }));
        Assert.Contains("không tồn tại hoặc không thuộc trường của bạn", await RefusedAsync(new { classIds = new[] { elsewhere.Id } }));
        await RefusedAsync(new { classIds = Array.Empty<long>() });
        await RefusedAsync(new { classIds = new[] { mine.Id }, openAt = DateTime.UtcNow.AddDays(2), dueAt = DateTime.UtcNow.AddDays(1) });
        Assert.Equal(0, await factory.WithDbAsync(db => db.AssignedLessons.CountAsync(a => a.PlannedLesson!.LessonId == lesson.Id)));

        // Giáo viên khác không giao được bài không phải của mình.
        var (other, _) = await Http.PostAsync<object>($"{T}/{lesson.Id}/assignments", new { classIds = new[] { colleagues.Id } }, otherToken);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task A_lesson_that_needs_the_previous_one_stays_locked_until_the_student_finishes_it_and_the_plan_can_be_reordered()
    {
        var school = await _k.Classroom.SchoolAsync();
        var token = school.TeacherToken;
        var schoolClass = await _k.Classroom.CreateClassAsync(token, "8A1", 8);
        var h = await _k.HeritageAsync("Cố đô Huế", events: 3);
        var first = await PublishedUnassignedAsync(token, 8, h.Id, "Bài một");
        var second = await PublishedUnassignedAsync(token, 8, h.Id, "Bài hai");
        var code1 = (await _k.AssignAsync(token, first.Id, schoolClass.Id)).Assigned.Single().AccessCode!;
        var code2 = (await _k.AssignAsync(token, second.Id, schoolClass.Id)).Assigned.Single().AccessCode!;

        var plan = await DiscoveryTestKit.Expect(Http.GetAsync<TeachingPlanDto>($"{Plans}/find?schoolYearId={schoolClass.SchoolYearId}&gradeSubjectId=8", token));
        Assert.Equal(["Bài một", "Bài hai"], plan.Lessons.Select(l => l.Title));
        var secondPlanned = plan.Lessons[1].Id;
        plan = await DiscoveryTestKit.Expect(Http.PutAsync<TeachingPlanDto>($"/api/v1/teacher/planned-lessons/{secondPlanned}", new { requiresPrevious = true }, token));
        Assert.Equal([false, true], plan.Lessons.Select(l => l.RequiresPrevious));

        var student = await _k.StudentTokenAsync(token, schoolClass.Id);
        var home = await DiscoveryTestKit.Expect(Http.GetAsync<StudentHomeDto>("/api/v1/student/home", student));
        Assert.Equal([("Bài một", false), ("Bài hai", true)], home.PlanLessons!.Select(l => (l.Title, l.Locked)));
        Assert.Equal("Bài một", home.PlanLessons![1].PreviousLessonTitle);
        Assert.All(home.PlanLessons!, l => Assert.Null(l.AccessCode));   // cấp 2: chưa mở bài thì chưa thấy mã

        var (locked, lockedBody) = await _k.OpenAsync(student, code2);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "LESSON_LOCKED"), (locked.StatusCode, lockedBody.ErrorCode));
        Assert.Equal("Em cần học xong bài \"Bài một\" trước rồi mới mở được bài này.", lockedBody.Message);

        // Bài một không có bài kiểm tra: mở bài là xong, bài hai mở được.
        await DiscoveryTestKit.Expect(_k.OpenAsync(student, code1));
        Assert.Equal(second.Id, (await DiscoveryTestKit.Expect(_k.OpenAsync(student, code2))).Id);
        var progress = await DiscoveryTestKit.Expect(Http.GetAsync<StudentProgressDto>("/api/v1/student/progress", student));
        Assert.Equal([false, false], progress.PlanLessons!.Select(l => l.Locked));
        Assert.Equal([code1, code2], progress.PlanLessons!.Select(l => l.AccessCode));

        // Đổi thứ tự: phải gửi đủ mọi bài, mỗi bài một lần.
        var (bad, _) = await Http.PutAsync<object>($"{Plans}/{plan.Id}/order", new { plannedLessonIds = new[] { secondPlanned } }, token);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        plan = await DiscoveryTestKit.Expect(Http.PutAsync<TeachingPlanDto>($"{Plans}/{plan.Id}/order",
            new { plannedLessonIds = new[] { secondPlanned, plan.Lessons[0].Id } }, token));
        Assert.Equal(["Bài hai", "Bài một"], plan.Lessons.Select(l => l.Title));

        // Bài đang giao cho lớp thì không bỏ khỏi kế hoạch được.
        var (remove, removeBody) = await Http.DeleteAsync<object>($"/api/v1/teacher/planned-lessons/{secondPlanned}", token);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "BLOCKED"), (remove.StatusCode, removeBody.ErrorCode));
    }

    [Fact]
    public async Task A_lesson_opens_only_from_the_time_set_for_the_class_and_can_be_withdrawn_until_a_student_has_opened_it()
    {
        var school = await _k.Classroom.SchoolAsync();
        var token = school.TeacherToken;
        var a1 = await _k.Classroom.CreateClassAsync(token, "8A1", 8);
        var a2 = await _k.Classroom.CreateClassAsync(token, "8A2", 8);
        var h = await _k.HeritageAsync("Phố cổ Hội An", events: 3);
        var lesson = await PublishedUnassignedAsync(token, 8, h.Id, "Hội An");
        var openAt = DateTime.UtcNow.AddDays(3);
        var result = await DiscoveryTestKit.Expect(Http.PostAsync<AssignLessonResultDto>($"{T}/{lesson.Id}/assignments",
            new { classIds = new[] { a1.Id, a2.Id }, openAt }, token));
        var row1 = result.Assigned.Single(a => a.ClassId == a1.Id);
        var row2 = result.Assigned.Single(a => a.ClassId == a2.Id);

        var student = await _k.StudentTokenAsync(token, a1.Id);
        var (early, earlyBody) = await _k.OpenAsync(student, row1.AccessCode!);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "LESSON_NOT_OPEN_YET"), (early.StatusCode, earlyBody.ErrorCode));
        Assert.StartsWith("Bài học chưa mở. Thầy cô hẹn mở bài cho lớp em lúc ", earlyBody.Message);

        // Bỏ giờ mở: em mở được ngay.
        var updated = await DiscoveryTestKit.Expect(Http.PutAsync<AssignedLessonDto>($"{Assignments}/{row1.Id}", new { openAt = (DateTime?)null }, token));
        Assert.Null(updated.OpenAt);
        await DiscoveryTestKit.Expect(_k.OpenAsync(student, row1.AccessCode!));
        Assert.Equal(1, (await DiscoveryTestKit.Expect(Http.GetAsync<AssignedLessonListDto>($"{T}/{lesson.Id}/assignments", token)))
            .Items.Single(a => a.Id == row1.Id).OpenedCount);

        // Lớp đã có em mở bài: không rút được, kết quả giữ nguyên. Lớp chưa ai mở: rút được, mã của lớp hết hiệu lực.
        var (blocked, blockedBody) = await Http.DeleteAsync<object>($"{Assignments}/{row1.Id}", token);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "BLOCKED"), (blocked.StatusCode, blockedBody.ErrorCode));
        var (withdrawn, _) = await Http.DeleteAsync<object>($"{Assignments}/{row2.Id}", token);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        var other = await _k.StudentTokenAsync(token, a2.Id, "Lê Văn Cường");
        var (gone, goneBody) = await _k.OpenAsync(other, row2.AccessCode!);
        Assert.Equal((HttpStatusCode.NotFound, "LESSON_CODE_INVALID"), (gone.StatusCode, goneBody.ErrorCode));

        // Giáo viên không dạy lớp thì không sửa, không rút bài đã giao cho lớp đó.
        var (_, otherToken) = await _k.Classroom.AnotherTeacherAsync(school);
        var (notMine, _) = await Http.DeleteAsync<object>($"{Assignments}/{row1.Id}", otherToken);
        Assert.Equal(HttpStatusCode.NotFound, notMine.StatusCode);
        Assert.Equal(ContentStatus.PUBLISHED, (await _k.GetAsync(token, lesson.Id)).Status);
    }
}
