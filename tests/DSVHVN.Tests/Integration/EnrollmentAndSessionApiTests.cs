using System.Net;
using DSVHVN.Application.Attempts;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Application.Curriculum;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Quizzes;
using DSVHVN.Application.Statistics;
using DSVHVN.Application.StudentAuth;
using DSVHVN.Application.Students;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Mô hình dữ liệu theo góp ý của hội đồng qua HTTP: quản trị trường phân công giáo viên dạy môn cho lớp, giáo viên được phân công thấy lớp và giao bài đúng môn,
/// chỉ giáo viên chủ nhiệm quản lý danh sách học sinh; chuyển lớp và lên lớp giữ tài khoản và kết quả; mỗi lớp một đợt kiểm tra với giờ và mã riêng.
/// </summary>
public sealed class EnrollmentAndSessionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly AttemptTestKit _a = new(factory);
    private QuizTestKit Q => _a.Quizzes;
    private LessonTestKit L => Q.Questions.Lesson;
    private ClassroomClient C => L.Classroom;
    private HttpClient Http => _a.Http;

    private const string OrgClasses = "/api/v1/org/classes";
    private const string OrgAssignments = "/api/v1/org/teaching-assignments";
    private const string TeacherClasses = "/api/v1/teacher/classes";

    private async Task<LessonDetailDto> PublishedUnassignedAsync(string token, int gradeSubjectId, long heritageId, string title)
    {
        var lesson = await L.CreateUnassignedAsync(token, gradeSubjectId, [heritageId], title);
        await L.SaveDraftAsync(token, lesson.Id, await L.ComposeAsync(token, lesson.Id));
        return (await L.PublishAsync(token, lesson.Id)).Lesson;
    }

    private Task<(HttpResponseMessage Response, Envelope<AssignLessonResultDto> Body)> AssignRawAsync(string token, long lessonId, params long[] classIds) =>
        Http.PostAsync<AssignLessonResultDto>($"/api/v1/teacher/lessons/{lessonId}/assignments", new { classIds }, token);

    private async Task<long> StudentIdAsync(long classId, string name) =>
        await factory.WithDbAsync(db => db.Students.InClass(classId).Where(s => s.FullName == name).Select(s => s.Id).SingleAsync());

    // ---- Phân công giảng dạy ----

    [Fact]
    public async Task A_subject_teacher_sees_the_class_assigns_lessons_of_that_subject_only_and_cannot_change_the_roster()
    {
        var school = await C.SchoolAsync();
        var (teacherB, tokenB) = await C.AnotherTeacherAsync(school);
        var a1 = await C.CreateClassAsync(school.TeacherToken, "8A1", 8);
        var other = await C.SchoolAsync();

        // Chưa phân công: giáo viên B không thấy lớp.
        var (hidden, _) = await Http.GetAsync<ClassDto>($"{TeacherClasses}/{a1.Id}", tokenB);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        // Quản trị trường xem lớp theo năm học: giáo viên chủ nhiệm và các môn của khối chưa có giáo viên.
        var list = await DiscoveryTestKit.Expect(Http.GetAsync<SchoolClassListDto>($"{OrgClasses}?schoolYearId={a1.SchoolYearId}", school.OrgAdminToken));
        var row = Assert.Single(list.Items, r => r.Id == a1.Id);
        Assert.Equal(school.Teacher.Id, row.HomeroomTeacherId);
        Assert.Null(Assert.Single(row.Subjects, x => x.GradeSubjectId == 8).TeacherId);

        var assignment = await DiscoveryTestKit.Expect(Http.PostAsync<TeachingAssignmentDto>(OrgAssignments,
            new { classId = a1.Id, gradeSubjectId = 8, teacherId = teacherB.Id }, school.OrgAdminToken), HttpStatusCode.Created);
        Assert.Equal((a1.Id, 8, teacherB.Id), (assignment.ClassId, assignment.GradeSubjectId, assignment.TeacherId));

        // Mỗi môn của lớp một giáo viên; môn phải của đúng khối; giáo viên phải của trường; giáo viên không vào phần phân công.
        var dup = await DiscoveryTestKit.Fail(Http.PostAsync<object>(OrgAssignments,
            new { classId = a1.Id, gradeSubjectId = 8, teacherId = school.Teacher.Id }, school.OrgAdminToken), HttpStatusCode.Conflict, MessageCodes.Duplicate);
        Assert.Contains(teacherB.FullName!, dup.Message);
        var (wrongGrade, _) = await Http.PostAsync<object>(OrgAssignments, new { classId = a1.Id, gradeSubjectId = 9, teacherId = teacherB.Id }, school.OrgAdminToken);
        var (foreign, _) = await Http.PostAsync<object>(OrgAssignments, new { classId = a1.Id, gradeSubjectId = 8, teacherId = other.Teacher.Id }, school.OrgAdminToken);
        var (byTeacher, _) = await Http.PostAsync<object>(OrgAssignments, new { classId = a1.Id, gradeSubjectId = 8, teacherId = teacherB.Id }, school.TeacherToken);
        var (otherSchool, _) = await Http.GetAsync<object>($"{OrgClasses}/{a1.Id}/students", other.OrgAdminToken);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.NotFound),
            (wrongGrade.StatusCode, foreign.StatusCode, byTeacher.StatusCode, otherSchool.StatusCode));

        // Giáo viên B thấy lớp (không phải chủ nhiệm), xem được học sinh nhưng không thêm được.
        var seen = await DiscoveryTestKit.Expect(Http.GetAsync<ClassDto>($"{TeacherClasses}/{a1.Id}", tokenB));
        Assert.Equal((false, school.Teacher.FullName), (seen.IsHomeroom, seen.HomeroomTeacherName));
        Assert.Equal([8], seen.MySubjects.Select(x => x.GradeSubjectId));
        var (roster, _) = await Http.GetAsync<StudentPageDto>($"{TeacherClasses}/{a1.Id}/students", tokenB);
        var (add, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a1.Id}/students", new { fullName = "Em Mới" }, tokenB);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NotFound), (roster.StatusCode, add.StatusCode));

        // Giao bài đúng môn được phân công; môn khác của khối thì không (giáo viên chủ nhiệm giao được mọi môn).
        var admin = await C.Platform.AdminTokenAsync();
        var subject = await DiscoveryTestKit.Expect(Http.PostAsync<AdminSubjectDto>("/api/v1/admin/subjects",
            new { name = "Giáo dục địa phương " + PlatformClient.Unique() }, admin), HttpStatusCode.Created);
        var extra = await DiscoveryTestKit.Expect(Http.PostAsync<GradeSubjectDto>("/api/v1/admin/grade-subjects",
            new { gradeId = 8, subjectId = subject.Id }, admin), HttpStatusCode.Created);
        var h = await L.HeritageAsync("Hoàng thành", events: 3);
        var ofSubject = await PublishedUnassignedAsync(tokenB, 8, h.Id, "Bài môn được phân công");
        var ofOther = await PublishedUnassignedAsync(tokenB, extra.Id, h.Id, "Bài môn khác");
        Assert.Single((await DiscoveryTestKit.Expect(AssignRawAsync(tokenB, ofSubject.Id, a1.Id))).Assigned);
        var (refused, refusedBody) = await AssignRawAsync(tokenB, ofOther.Id, a1.Id);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("không phải lớp bạn chủ nhiệm hoặc được phân công dạy môn", refusedBody.Message);
        var homeroomLesson = await PublishedUnassignedAsync(school.TeacherToken, extra.Id, h.Id, "Bài của chủ nhiệm");
        Assert.Single((await DiscoveryTestKit.Expect(AssignRawAsync(school.TeacherToken, homeroomLesson.Id, a1.Id))).Assigned);

        // Đổi giáo viên rồi bỏ phân công: B không còn thấy lớp; nhật ký ghi đủ.
        var changed = await DiscoveryTestKit.Expect(Http.PutAsync<TeachingAssignmentDto>($"{OrgAssignments}/{assignment.Id}",
            new { teacherId = school.Teacher.Id }, school.OrgAdminToken));
        Assert.Equal(school.Teacher.Id, changed.TeacherId);
        var (gone, _) = await Http.GetAsync<ClassDto>($"{TeacherClasses}/{a1.Id}", tokenB);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        await DiscoveryTestKit.Expect(Http.DeleteAsync<object>($"{OrgAssignments}/{assignment.Id}", school.OrgAdminToken));
        Assert.Equal(0, await factory.WithDbAsync(db => db.TeachingAssignments.CountAsync(t => t.ClassId == a1.Id)));
        Assert.Equal(3, await factory.WithDbAsync(db => db.AuditLogs.CountAsync(l => l.TargetType == Domain.Audit.AuditTargets.TeachingAssignments
            && l.TargetId == assignment.Id)));
    }

    // ---- Chuyển lớp và lên lớp ----

    [Fact]
    public async Task Transfer_and_promotion_move_the_enrollment_and_keep_the_account()
    {
        var school = await C.SchoolAsync();
        var (_, tokenB) = await C.AnotherTeacherAsync(school);
        var a1 = await C.CreateClassAsync(school.TeacherToken, "8A1", 8);
        var a2 = await C.CreateClassAsync(school.TeacherToken, "8A2", 8);
        var entry = (await C.AddStudentAsync(school.TeacherToken, a1.Id, "Lê Văn Chuyển")).Sheet.Entries.Single();
        var token = await C.ReadyStudentTokenAsync(entry);
        var id = await StudentIdAsync(a1.Id, "Lê Văn Chuyển");

        // Lớp đến phải khác lớp, cùng năm học; giáo viên không chủ nhiệm lớp không chuyển được.
        var (same, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a1.Id}/students/{id}/transfer", new { targetClassId = a1.Id }, school.TeacherToken);
        var (missing, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a1.Id}/students/{id}/transfer", new { }, school.TeacherToken);
        var (notHomeroom, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a1.Id}/students/{id}/transfer", new { targetClassId = a2.Id }, tokenB);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.NotFound), (same.StatusCode, missing.StatusCode, notHomeroom.StatusCode));

        // Lớp đến phải cùng khối: 8A1 sang 11A2 cùng năm học bị từ chối ở ô lớp chuyển đến.
        var eleven = await C.CreateClassAsync(school.TeacherToken, "11A2", 11);
        var (otherGrade, otherGradeBody) = await Http.PostAsync<object>($"{TeacherClasses}/{a1.Id}/students/{id}/transfer",
            new { targetClassId = eleven.Id }, school.TeacherToken);
        Assert.Equal(HttpStatusCode.BadRequest, otherGrade.StatusCode);
        Assert.Contains("cùng khối 8", otherGradeBody.Errors!["targetClassId"]);
        var (orgOtherGrade, _) = await Http.PostAsync<object>($"{OrgClasses}/{a1.Id}/students/{id}/transfer",
            new { targetClassId = eleven.Id }, school.OrgAdminToken);
        Assert.Equal(HttpStatusCode.BadRequest, orgOtherGrade.StatusCode);

        var moved = await DiscoveryTestKit.Expect(Http.PostAsync<StudentTransferResultDto>(
            $"{TeacherClasses}/{a1.Id}/students/{id}/transfer", new { targetClassId = a2.Id }, school.TeacherToken));
        Assert.Equal((a1.Id, a2.Id, id), (moved.FromClassId, moved.ToClassId, moved.Student.Id));
        Assert.Contains("8A2", moved.Message);

        // Lớp cũ không còn em; lớp mới có em đang học; em vẫn đăng nhập với tài khoản cũ và thấy lớp mới.
        var oldList = await DiscoveryTestKit.Expect(Http.GetAsync<StudentPageDto>($"{TeacherClasses}/{a1.Id}/students", school.TeacherToken));
        var newList = await DiscoveryTestKit.Expect(Http.GetAsync<StudentPageDto>($"{TeacherClasses}/{a2.Id}/students", school.TeacherToken));
        Assert.DoesNotContain(oldList.Items, s => s.Id == id);
        Assert.Equal(EnrollmentStatus.ACTIVE, Assert.Single(newList.Items, s => s.Id == id).EnrollmentStatus);
        Assert.Equal("8A2", (await DiscoveryTestKit.Expect(Http.GetAsync<StudentClassDto>("/api/v1/student/class", token))).Name);

        // Lên lớp sang lớp của năm học sau (khối trên một bậc); khối thấp hơn hoặc cùng năm học thì từ chối.
        var nine = await C.CreateClassAsync(school.TeacherToken, "9A2", 9, "2027-2028");
        var seven = await C.CreateClassAsync(school.TeacherToken, "7A2", 7, "2027-2028");
        var (lower, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a2.Id}/promote", new { targetClassId = seven.Id }, school.TeacherToken);
        var (sameYear, _) = await Http.PostAsync<object>($"{TeacherClasses}/{a2.Id}/promote", new { targetClassId = a1.Id }, school.TeacherToken);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (lower.StatusCode, sameYear.StatusCode));

        var promoted = await DiscoveryTestKit.Expect(Http.PostAsync<ClassPromotionResultDto>($"{TeacherClasses}/{a2.Id}/promote",
            new { targetClassId = nine.Id }, school.TeacherToken));
        Assert.Equal((1, 0), (promoted.Promoted, promoted.Remaining));

        // Lớp cũ vẫn có em ở trạng thái đã học xong (xem kết quả cũ); em có đúng một ghi danh đang học; tài khoản và mã giữ nguyên.
        var afterList = await DiscoveryTestKit.Expect(Http.GetAsync<StudentPageDto>($"{TeacherClasses}/{a2.Id}/students?status=all", school.TeacherToken));
        Assert.Equal(EnrollmentStatus.COMPLETED, Assert.Single(afterList.Items, s => s.Id == id).EnrollmentStatus);
        var enrollments = await factory.WithDbAsync(db => db.Enrollments.Where(e => e.StudentId == id).OrderBy(e => e.Id)
            .Select(e => new { e.ClassId, e.Status, e.LeftAt }).ToListAsync());
        Assert.Equal([(a1.Id, EnrollmentStatus.TRANSFERRED), (a2.Id, EnrollmentStatus.COMPLETED), (nine.Id, EnrollmentStatus.ACTIVE)],
            enrollments.Select(e => (e.ClassId, e.Status)));
        Assert.All(enrollments.Take(2), e => Assert.NotNull(e.LeftAt));
        var me = await DiscoveryTestKit.Expect(Http.GetAsync<StudentClassDto>("/api/v1/student/class", token));
        Assert.Equal(("9A2", 9), (me.Name, me.Grade));

        // Quản trị trường chuyển lớp không cần là giáo viên chủ nhiệm; xem được học sinh của lớp.
        var nine2 = await C.CreateClassAsync(tokenB, "9A3", 9, "2027-2028");
        await DiscoveryTestKit.Expect(Http.PostAsync<StudentTransferResultDto>($"{OrgClasses}/{nine.Id}/students/{id}/transfer",
            new { targetClassId = nine2.Id }, school.OrgAdminToken));
        var roster = await DiscoveryTestKit.Expect(Http.GetAsync<SchoolClassStudentListDto>($"{OrgClasses}/{nine2.Id}/students", school.OrgAdminToken));
        Assert.Equal(entry.StudentCode, Assert.Single(roster.Items).StudentCode);
    }

    // ---- Đợt kiểm tra theo lớp ----

    [Fact]
    public async Task Each_class_takes_the_quiz_in_its_own_session_with_its_own_times_and_code()
    {
        var s = await Q.SetupAsync(2);
        var grade = await L.GradeOfAsync(s.ClassId);
        var ready = await Q.ReadyQuizAsync(s);
        var c2 = await C.CreateClassAsync(s.Token, "Lớp hai", grade);
        await L.AssignAsync(s.Token, s.LessonId, c2.Id);

        // Giao bài cho lớp thứ hai: bài kiểm tra nháp có thêm đợt với giờ chung; phát hành sinh mã riêng cho từng lớp.
        var published = await Q.PublishAsync(s.Token, ready.Id);
        var sessions = (await DiscoveryTestKit.Expect(Http.GetAsync<QuizSessionListDto>($"{QuizTestKit.Quizzes}/{ready.Id}/sessions", s.Token))).Items;
        Assert.Equal(2, sessions.Count);
        Assert.All(sessions, x => Assert.Matches("^KT[2-9A-HJ-NP-Z]{6}$", x.AccessCode!));
        Assert.NotEqual(sessions[0].AccessCode, sessions[1].AccessCode);
        Assert.Null(published.Quiz.AccessCode);
        Assert.Equal(2, published.Quiz.Sessions.Count);
        var first = sessions.Single(x => x.ClassId == s.ClassId);
        var second = sessions.Single(x => x.ClassId == c2.Id);
        Assert.Contains(first.AccessCode!, published.Message);

        // Đặt giờ riêng: lớp một mở ngay, lớp hai vẫn chưa tới giờ.
        var now = DateTime.UtcNow;
        var updated = await DiscoveryTestKit.Expect(Http.PutAsync<QuizSessionDto>($"/api/v1/teacher/quiz-sessions/{first.Id}",
            new { openAt = now.AddHours(-1), closeAt = now.AddHours(3) }, s.Token));
        Assert.Equal(QuizOpenState.OPEN, updated.OpenState);
        var (otherTeacher, _) = await Http.PutAsync<object>($"/api/v1/teacher/quiz-sessions/{first.Id}",
            new { openAt = now.AddHours(-1), closeAt = now.AddHours(3) }, (await C.SchoolAsync()).TeacherToken);
        Assert.Equal(HttpStatusCode.NotFound, otherTeacher.StatusCode);

        var tok1 = await L.StudentTokenAsync(s.Token, s.ClassId, "Em lớp một");
        var tok2 = await L.StudentTokenAsync(s.Token, c2.Id, "Em lớp hai");
        var intro1 = await _a.IntroAsync(tok1, ready.Id);
        var intro2 = await _a.IntroAsync(tok2, ready.Id);
        Assert.Equal((StudentQuizState.OPEN, first.AccessCode, first.Id), (intro1.State, intro1.AccessCode, intro1.QuizSessionId));
        Assert.Equal((StudentQuizState.NOT_OPEN, second.AccessCode), (intro2.State, intro2.AccessCode));
        var (early, _) = await _a.StartRawAsync(tok2, ready.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);
        var attempt = await _a.StartAsync(tok1, ready.Id);

        // Mã bài kiểm tra chỉ mở bài cho đúng lớp của mã.
        var (own, ownBody) = await L.OpenAsync(tok1, first.AccessCode!);
        Assert.Equal((HttpStatusCode.OK, (long?)ready.Id), (own.StatusCode, ownBody.Data!.FocusQuizId));
        Assert.Equal(first.AccessCode, ownBody.Data.Quizzes.Single(q => q.Id == ready.Id).AccessCode);
        var (wrong, _) = await L.OpenAsync(tok1, second.AccessCode!);
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);

        // Em đang làm dở thì không chuyển lớp được; nộp xong thì chuyển, kết quả vẫn tính cho lớp đã làm bài.
        var studentId = await StudentIdAsync(s.ClassId, "Em lớp một");
        var (busy, _) = await Http.PostAsync<object>($"{TeacherClasses}/{s.ClassId}/students/{studentId}/transfer", new { targetClassId = c2.Id }, s.Token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, busy.StatusCode);
        await _a.SubmitAsync(tok1, attempt.Id);
        await DiscoveryTestKit.Expect(Http.PostAsync<StudentTransferResultDto>($"{TeacherClasses}/{s.ClassId}/students/{studentId}/transfer",
            new { targetClassId = c2.Id }, s.Token));
        var results1 = await DiscoveryTestKit.Expect(Http.GetAsync<QuizResultsOverviewDto>($"{QuizTestKit.Quizzes}/{ready.Id}/results?classId={s.ClassId}", s.Token));
        var results2 = await DiscoveryTestKit.Expect(Http.GetAsync<QuizResultsOverviewDto>($"{QuizTestKit.Quizzes}/{ready.Id}/results?classId={c2.Id}", s.Token));
        Assert.Equal((1, 0), (results1.Submitted, results2.Submitted));
        // Ở lớp mới em làm trong đợt của lớp mới (mỗi em một lượt mỗi đợt).
        var moved = await _a.IntroAsync(tok1, ready.Id);
        Assert.Equal((second.Id, StudentQuizState.NOT_OPEN), (moved.QuizSessionId, moved.State));

        // Giao bài cho lớp thứ ba sau khi phát hành: tự thêm đợt có mã; giờ các lớp đang khác nhau nên lớp mới chờ đặt giờ.
        var c3 = await C.CreateClassAsync(s.Token, "Lớp ba", grade);
        await L.AssignAsync(s.Token, s.LessonId, c3.Id);
        var third = (await DiscoveryTestKit.Expect(Http.GetAsync<QuizSessionListDto>($"{QuizTestKit.Quizzes}/{ready.Id}/sessions", s.Token)))
            .Items.Single(x => x.ClassId == c3.Id);
        Assert.Equal((true, true), (third.AccessCode is not null, third.NeedsSchedule));

        // Đóng riêng lớp hai: bài kiểm tra vẫn phát hành cho các lớp khác; đóng nốt các lớp thì bài đóng.
        var closed = await DiscoveryTestKit.Expect(Http.PostAsync<CloseQuizSessionResultDto>($"/api/v1/teacher/quiz-sessions/{second.Id}/close", null, s.Token));
        Assert.Equal((QuizSessionStatus.CLOSED, false), (closed.Session.Status, closed.QuizClosed));
        Assert.Equal(StudentQuizState.CLOSED, (await _a.IntroAsync(tok2, ready.Id)).State);
        Assert.Equal(StudentQuizState.CLOSED, (await _a.IntroAsync(tok1, ready.Id)).State);   // em 1 nay học lớp hai
        await DiscoveryTestKit.Expect(Http.PostAsync<CloseQuizSessionResultDto>($"/api/v1/teacher/quiz-sessions/{first.Id}/close", null, s.Token));
        var last = await DiscoveryTestKit.Expect(Http.PostAsync<CloseQuizSessionResultDto>($"/api/v1/teacher/quiz-sessions/{third.Id}/close", null, s.Token));
        Assert.True(last.QuizClosed);
        Assert.Equal(QuizStatus.CLOSED, (await Q.GetAsync(s.Token, ready.Id)).Status);
    }

    // ---- Bắt đầu bài kiểm tra theo trạng thái của bài học ----

    [Fact]
    public async Task Starting_a_quiz_is_refused_while_its_lesson_is_not_open_yet_or_locked()
    {
        var s = await Q.SetupAsync(2);
        var quiz = await _a.OpenQuizAsync(setup: s, studentName: "Em Chờ Mở");

        // Bài học của lớp chưa tới giờ mở.
        await factory.WithDbAsync(async db =>
        {
            var row = await db.AssignedLessons.SingleAsync(a => a.ClassId == s.ClassId && a.PlannedLesson!.LessonId == s.LessonId);
            row.OpenAt = DateTime.UtcNow.AddDays(1);
            return await db.SaveChangesAsync();
        });
        await DiscoveryTestKit.Fail(Http.PostAsync<object>($"{AttemptTestKit.Student}/quizzes/{quiz.Id}/attempts", null, quiz.StudentToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.LessonNotOpenYet);

        // Bài học bị khóa: phải học xong bài trước mà em chưa học.
        var before = await Q.AnotherLessonAsync(s, "Bài học phải học trước");
        await factory.WithDbAsync(async db =>
        {
            var row = await db.AssignedLessons.SingleAsync(a => a.ClassId == s.ClassId && a.PlannedLesson!.LessonId == s.LessonId);
            row.OpenAt = null;
            var plannedQuizLesson = await db.PlannedLessons.SingleAsync(p => p.LessonId == s.LessonId);
            var plannedBefore = await db.PlannedLessons.SingleAsync(p => p.LessonId == before.Id);
            (plannedBefore.SortOrder, plannedQuizLesson.SortOrder, plannedQuizLesson.RequiresPrevious) = (1, 2, true);
            return await db.SaveChangesAsync();
        });
        var locked = await DiscoveryTestKit.Fail(Http.PostAsync<object>($"{AttemptTestKit.Student}/quizzes/{quiz.Id}/attempts", null, quiz.StudentToken),
            HttpStatusCode.UnprocessableEntity, MessageCodes.LessonLocked);
        Assert.Contains("Bài học phải học trước", locked.Message);
        Assert.Equal(0, await factory.WithDbAsync(db => db.Attempts.CountAsync(a => a.QuizId == quiz.Id)));
    }
}
