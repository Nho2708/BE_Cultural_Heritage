using DSVHVN.Application.Attempts;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Quizzes;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Notifications;
using DSVHVN.Domain.Rules;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Notifications;

public sealed class NotifyClassRequestValidator : AbstractValidator<NotifyClassRequest>
{
    public NotifyClassRequestValidator() =>
        RuleFor(x => x.Message).OptionalText("Lời nhắn", StudentNotificationRules.MessageMaxLength);
}

/// <summary>
/// Thông báo cho học sinh: thầy cô gửi cho cả lớp về một bài học đã xuất bản hoặc một bài kiểm tra đang phát hành (giao bài về nhà), em xem ở nút Thông báo
/// trên trang học và mở được bài ngay, không phải gõ mã. Chỉ gửi cho em còn hoạt động của lớp đã được giao bài mà thầy cô đang dạy; mỗi thông báo ghi bài đã giao
/// cho lớp (<c>assigned_lesson_id</c>) để biết mã bài học của lớp.
/// </summary>
public sealed class StudentNotificationService(IAppDbContext db, RequestValidator validator, TeachingPlanService plans, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<NotifyClassResultDto> NotifyLessonAsync(Actor actor, long lessonId, NotifyClassRequest request, CancellationToken ct)
    {
        const string action = "gửi thông báo";
        await validator.EnsureValidAsync(request, ct);
        await db.FindLessonAsync(actor, lessonId, action, tracking: false, ct);
        var taught = db.ClassesTaughtBy(actor).Select(c => c.Id);
        var mine = await db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == lessonId && taught.Contains(a.ClassId))
            .Where(a => request.ClassId == null || a.ClassId == request.ClassId).Select(a => a.Id).ToListAsync(ct);
        if (mine.Count == 0)
            throw request.ClassId is null
                ? AppException.BusinessRule(Messages.Blocked(action, "Bài học chưa giao cho lớp nào. Hãy giao bài cho lớp trước."))
                : AppException.Validation("classId", Messages.Invalid("Lớp nhận thông báo", "lớp chưa được giao bài này hoặc không phải lớp bạn đang dạy"));
        if (mine.Count > 1) throw AppException.Validation("classId", Messages.Required("lớp nhận thông báo"));
        return await NotifyAssignedLessonAsync(actor, mine[0], request, ct);
    }

    /// <summary>Gửi thông báo bài học cho đúng một lớp đã được giao bài (lớp thầy cô đang dạy); ghi lúc gửi vào bài đã giao.</summary>
    public async Task<NotifyClassResultDto> NotifyAssignedLessonAsync(Actor actor, long assignmentId, NotifyClassRequest request, CancellationToken ct)
    {
        const string action = "gửi thông báo";
        await validator.EnsureValidAsync(request, ct);
        var assignment = await plans.FindManagedAsync(actor, assignmentId, action, ct);
        var lesson = await db.PlannedLessons.Where(p => p.Id == assignment.PlannedLessonId).Select(p => new { p.Lesson!.Id, p.Lesson.Title, p.Lesson.Status })
            .SingleAsync(ct);
        if (lesson.Status != ContentStatus.PUBLISHED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Bài học chưa xuất bản nên học sinh chưa mở được."));

        var title = $"Bài học mới: {lesson.Title}";
        var body = StudentNotificationRules.BodyOr(request.Message, $"Thầy cô giao bài học \"{lesson.Title}\". Em mở bài để học nhé.");
        var result = await SendAsync(actor, StudentNotificationKind.LESSON, [(assignment.ClassId, assignment.Id)], lesson.Id, null, title, body, action, ct);
        assignment.NotifiedAt = Now;
        await db.SaveChangesAsync(ct);
        return result;
    }

    public async Task<NotifyClassResultDto> NotifyQuizAsync(Actor actor, long quizId, NotifyClassRequest request, CancellationToken ct)
    {
        const string action = "gửi thông báo";
        await validator.EnsureValidAsync(request, ct);
        var quiz = await db.QuizzesOf(actor).AsNoTracking().Where(q => q.Id == quizId)
            .Select(q => new { q.Id, q.Name, q.Status, q.LessonId })
            .SingleOrDefaultAsync(ct)
            ?? throw AppException.NotFound(Messages.NotFound(action, "bài kiểm tra của bạn"));
        // Mỗi lớp nhận thông báo theo đợt kiểm tra của lớp (giờ mở, giờ đóng của lớp).
        var taught = db.ClassesTaughtBy(actor).Select(c => c.Id);
        var sessions = await db.QuizSessions.AsNoTracking()
            .Where(x => x.QuizId == quizId && x.AssignedLesson!.Class!.DeletedAt == null && taught.Contains(x.AssignedLesson.ClassId))
            .Where(x => request.ClassId == null || x.AssignedLesson!.ClassId == request.ClassId)
            .Select(x => new { x.AssignedLesson!.ClassId, x.AssignedLessonId, x.AssignedLesson.Class!.Grade, x.Status, x.OpenAt, x.CloseAt })
            .ToListAsync(ct);
        if (sessions.Count == 0)
            throw request.ClassId is null
                ? AppException.BusinessRule(Messages.Blocked(action, "Bài học của bài kiểm tra chưa giao cho lớp nào. Hãy giao bài cho lớp trước."))
                : AppException.Validation("classId", Messages.Invalid("Lớp nhận thông báo", "lớp chưa được giao bài học này hoặc không phải lớp bạn đang dạy"));
        var now = Now;
        var open = sessions.Where(x => QuizRules.SessionStateOf(quiz.Status, x.Status, x.OpenAt, x.CloseAt, SchoolClass.SchoolLevelOf(x.Grade), now)
                is QuizOpenState.OPEN or QuizOpenState.NOT_OPEN
            && !QuizRules.NeedsSchedule(SchoolClass.SchoolLevelOf(x.Grade), x.OpenAt, x.CloseAt)).ToList();
        if (open.Count == 0)
            throw AppException.BusinessRule(Messages.Blocked(action,
                "Chỉ gửi được khi bài kiểm tra đang phát hành, lớp đã có giờ làm bài và chưa hết hạn nhận bài."));
        var targets = open.Select(x => (x.ClassId, (long?)x.AssignedLessonId)).ToList();

        var title = $"Bài kiểm tra mới: {quiz.Name}";
        var closes = open.Select(x => x.CloseAt).Distinct().ToList();
        var fallback = closes is [{ } close]
            ? $"Thầy cô giao bài kiểm tra \"{quiz.Name}\", hạn nộp {QuizRules.FormatVietnamTime(close)}."
            : $"Thầy cô giao bài kiểm tra \"{quiz.Name}\". Em vào làm bài nhé.";
        return await SendAsync(actor, StudentNotificationKind.QUIZ, targets, quiz.LessonId, quiz.Id, title, StudentNotificationRules.BodyOr(request.Message, fallback), action, ct);
    }

    /// <summary>Mỗi em còn hoạt động của các lớp nhận một dòng thông báo, ghi bài đã giao cho lớp của em.</summary>
    private async Task<NotifyClassResultDto> SendAsync(
        Actor actor, StudentNotificationKind kind, IReadOnlyList<(long ClassId, long? AssignedLessonId)> targets, long lessonId, long? quizId, string title, string body,
        string action, CancellationToken ct)
    {
        var classIds = targets.Select(t => t.ClassId).ToList();
        var assignmentOf = targets.ToDictionary(t => t.ClassId, t => t.AssignedLessonId);
        var students = await db.Enrollments.AsNoTracking()
            .Where(e => classIds.Contains(e.ClassId) && e.Status == EnrollmentStatus.ACTIVE && e.Student!.DeletedAt == null && e.Student.IsActive)
            .Select(e => new { Id = e.StudentId, e.ClassId }).ToListAsync(ct);
        if (students.Count == 0) throw AppException.BusinessRule(Messages.Blocked(action, "Lớp chưa có học sinh."));

        var now = Now;
        db.StudentNotifications.AddRange(students.Select(s => new StudentNotification
        {
            StudentId = s.Id, Kind = kind, LessonId = lessonId, AssignedLessonId = assignmentOf[s.ClassId], QuizId = quizId, Title = title, Body = body,
            SentBy = actor.UserId, CreatedAt = now,
        }));
        await db.SaveChangesAsync(ct);
        return new NotifyClassResultDto(students.Count, $"Đã gửi thông báo cho {students.Count} học sinh.");
    }

    /// <summary>Thông báo của em, mới nhất trước, kèm số thông báo chưa đọc. Bài học đã gỡ khỏi lớp thì không hiện.</summary>
    public async Task<StudentNotificationPageDto> ListAsync(Actor actor, int? page, int? pageSize, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var mine = db.StudentNotifications.AsNoTracking()
            .Where(n => n.StudentId == student.Id && n.Lesson!.DeletedAt == null && n.Lesson.Status == ContentStatus.PUBLISHED);
        var unread = await mine.CountAsync(n => n.ReadAt == null, ct);
        var paged = await mine.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Select(n => new StudentNotificationDto(n.Id, n.Kind, n.Title, n.Body, n.LessonId,
                n.AssignedLesson != null
                    ? n.AssignedLesson.AccessCode
                    : db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == n.LessonId && a.ClassId == student.ClassId).Select(a => a.AccessCode).FirstOrDefault(),
                n.QuizId, n.CreatedAt, n.ReadAt != null))
            .ToPagedAsync(page, pageSize, ct);
        return new StudentNotificationPageDto(paged.Items, paged.Page, paged.PageSize, paged.TotalItems, paged.TotalPages, unread);
    }

    public async Task MarkReadAsync(Actor actor, long id, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var notification = await db.StudentNotifications.SingleOrDefaultAsync(n => n.Id == id && n.StudentId == student.Id, ct)
                           ?? throw AppException.NotFound(Messages.NotFound("đánh dấu đã đọc", "thông báo của em"));
        notification.ReadAt ??= Now;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(Actor actor, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var unread = await db.StudentNotifications.Where(n => n.StudentId == student.Id && n.ReadAt == null).ToListAsync(ct);
        var now = Now;
        foreach (var notification in unread) notification.ReadAt = now;
        await db.SaveChangesAsync(ct);
    }
}
