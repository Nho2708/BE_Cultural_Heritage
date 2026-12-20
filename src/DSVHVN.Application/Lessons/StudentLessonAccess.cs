using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Lessons;

/// <summary>
/// Một bài học đã giao cho lớp của em, theo thứ tự kế hoạch dạy học. <see cref="Locked"/> bật khi bài có "phải học xong bài trước" mà em chưa học xong
/// bài liền trước (cùng kế hoạch, đã giao cho lớp em, đang xuất bản); <see cref="PreviousLessonTitle"/> là tên bài đó. <see cref="NotOpenYet"/> bật khi chưa tới
/// giờ thầy cô hẹn mở cho lớp.
/// </summary>
public sealed record ClassPlanLesson(
    long AssignedLessonId,
    long TeachingPlanId,
    long LessonId,
    string? Title,
    string? AccessCode,
    int SortOrder,
    bool RequiresPrevious,
    DateTime? OpenAt,
    DateTime? DueAt,
    DateTime? CreatedAt,
    bool Completed,
    bool Locked,
    long? PreviousLessonId,
    string? PreviousLessonTitle,
    bool NotOpenYet,
    bool Opened);

/// <summary>
/// Bài học của lớp em qua bài đã giao (<c>assigned_lessons</c>): danh sách theo thứ tự kế hoạch kèm trạng thái khóa, và kiểm em có mở được một bài không.
/// Dùng chung cho mở bài bằng mã, bắt đầu bài kiểm tra, trang học và tiến độ để mọi nơi khóa bài giống nhau.
/// </summary>
public static class StudentLessonAccess
{
    /// <summary>
    /// Các bài đang xuất bản, chưa xóa đã giao cho lớp <paramref name="classId"/>, xếp theo kế hoạch (thứ tự môn, kế hoạch) rồi thứ tự bài trong kế hoạch.
    /// "Đã học xong" của em tính theo <see cref="TeachingPlanRules.IsDoneForNext"/>.
    /// </summary>
    public static async Task<List<ClassPlanLesson>> ForClassAsync(IAppDbContext db, long studentId, long classId, DateTime now, CancellationToken ct)
    {
        var rows = await db.AssignedLessons.AsNoTracking()
            .Where(a => a.ClassId == classId && a.PlannedLesson!.Lesson!.DeletedAt == null && a.PlannedLesson.Lesson.Status == ContentStatus.PUBLISHED)
            .OrderBy(a => a.PlannedLesson!.TeachingPlan!.GradeSubject!.Subject!.SortOrder).ThenBy(a => a.PlannedLesson!.TeachingPlanId)
            .ThenBy(a => a.PlannedLesson!.SortOrder).ThenBy(a => a.PlannedLessonId)
            .Select(a => new
            {
                a.Id, a.PlannedLesson!.TeachingPlanId, a.PlannedLesson.LessonId, a.PlannedLesson.Lesson!.Title, a.AccessCode, a.PlannedLesson.SortOrder,
                a.PlannedLesson.RequiresPrevious, a.OpenAt, a.DueAt, a.PlannedLesson.Lesson.CreatedAt,
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var lessonIds = rows.Select(r => r.LessonId).Distinct().ToList();
        var completionRows = (await db.LessonCompletions.AsNoTracking()
            .Where(c => c.StudentId == studentId && lessonIds.Contains(c.LessonId)).Select(c => c.LessonId).ToListAsync(ct)).ToHashSet();
        var opened = (await db.LessonVisits.AsNoTracking()
            .Where(v => v.StudentId == studentId && lessonIds.Contains(v.LessonId)).Select(v => v.LessonId).ToListAsync(ct)).ToHashSet();
        var quizzes = await db.Quizzes.AsNoTracking()
            .Where(q => lessonIds.Contains(q.LessonId) && q.DeletedAt == null && (q.Status == QuizStatus.PUBLISHED || q.Status == QuizStatus.CLOSED))
            .Select(q => new { q.Id, q.LessonId })
            .ToListAsync(ct);
        var quizIds = quizzes.Select(q => q.Id).ToList();
        var done = (await db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == studentId && a.Status != AttemptStatus.IN_PROGRESS && quizIds.Contains(a.QuizId))
            .Select(a => a.QuizId).Distinct().ToListAsync(ct)).ToHashSet();

        bool Completed(long lessonId)
        {
            var own = quizzes.Where(q => q.LessonId == lessonId).Select(q => q.Id).ToList();
            return TeachingPlanRules.IsDoneForNext(completionRows.Contains(lessonId), own.Count, own.Count(done.Contains), opened.Contains(lessonId));
        }

        var result = new List<ClassPlanLesson>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var previous = i > 0 && rows[i - 1].TeachingPlanId == r.TeachingPlanId ? rows[i - 1] : null;
            var locked = r.RequiresPrevious && previous is not null && !Completed(previous.LessonId);
            result.Add(new ClassPlanLesson(
                r.Id, r.TeachingPlanId, r.LessonId, r.Title, r.AccessCode, r.SortOrder, r.RequiresPrevious, r.OpenAt, r.DueAt, r.CreatedAt,
                Completed(r.LessonId), locked, previous?.LessonId, previous?.Title, r.OpenAt is { } open && now < open, opened.Contains(r.LessonId)));
        }
        return result;
    }

    /// <summary>
    /// Em mở được bài đã giao cho lớp em không: chưa tới giờ mở thì 422 <see cref="MessageCodes.LessonNotOpenYet"/>; bài bị khóa vì chưa học xong bài trước thì
    /// 422 <see cref="MessageCodes.LessonLocked"/> kèm tên bài trước. Bài không giao cho lớp em thì trả null để người gọi báo lỗi theo ngữ cảnh của mình.
    /// </summary>
    public static async Task<ClassPlanLesson?> EnsureCanOpenAsync(IAppDbContext db, long studentId, long classId, long lessonId, DateTime now, CancellationToken ct)
    {
        var entry = (await ForClassAsync(db, studentId, classId, now, ct)).FirstOrDefault(l => l.LessonId == lessonId);
        if (entry is null) return null;
        if (entry.NotOpenYet) throw AppException.BusinessRule(Messages.LessonNotOpenYet(entry.OpenAt!.Value));
        if (entry.Locked) throw AppException.BusinessRule(Messages.LessonLocked(entry.PreviousLessonTitle));
        return entry;
    }
}
