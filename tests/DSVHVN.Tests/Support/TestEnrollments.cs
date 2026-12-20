using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Quizzes;
using DSVHVN.Domain.Rules;
using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Tests;

/// <summary>Ghi danh học sinh vào lớp khi dựng dữ liệu kiểm thử thẳng trong CSDL.</summary>
public static class TestEnrollments
{
    /// <summary>Học sinh đang học lớp (ghi danh đang học).</summary>
    public static IQueryable<Student> InClass(this IQueryable<Student> students, long classId) =>
        students.Where(s => s.Enrollments.Any(e => e.ClassId == classId && e.Status == EnrollmentStatus.ACTIVE));

    /// <summary>Một ghi danh đang học vào lớp, gắn vào học sinh mới.</summary>
    public static List<Enrollment> ActiveIn(long classId) =>
        [new Enrollment { ClassId = classId, EnrolledAt = DateTime.UtcNow, Status = EnrollmentStatus.ACTIVE }];
}

/// <summary>Đợt kiểm tra của từng lớp khi dựng dữ liệu kiểm thử thẳng trong CSDL.</summary>
public static class TestQuizSessions
{
    /// <summary>
    /// Thêm đợt còn thiếu cho mọi lớp đã được giao bài học của bài kiểm tra (như khi giáo viên giao bài), giờ theo giờ chung của các đợt đang có; bài đã phát hành
    /// thì đợt mới có mã. Đã lưu.
    /// </summary>
    public static async Task<List<QuizSession>> EnsureAsync(AppDbContext db, long quizId)
    {
        var quiz = await db.Quizzes.Include(q => q.Sessions).SingleAsync(q => q.Id == quizId);
        var assignments = await db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == quiz.LessonId).OrderBy(a => a.Id).Select(a => a.Id).ToListAsync();
        var open = quiz.Sessions.Select(s => s.OpenAt).Distinct().ToList();
        var close = quiz.Sessions.Select(s => s.CloseAt).Distinct().ToList();
        foreach (var id in assignments.Where(id => quiz.Sessions.All(s => s.AssignedLessonId != id)))
        {
            var session = new QuizSession
            {
                QuizId = quiz.Id, AssignedLessonId = id, OpenAt = open.Count == 1 ? open[0] : null, CloseAt = close.Count == 1 ? close[0] : null,
                AccessCode = quiz.Status == QuizStatus.DRAFT ? null : QuizCodes.NewCode(),
                Status = quiz.Status == QuizStatus.CLOSED ? QuizSessionStatus.CLOSED : QuizSessionStatus.ACTIVE, CreatedAt = DateTime.UtcNow,
            };
            quiz.Sessions.Add(session);
            db.QuizSessions.Add(session);
        }
        await db.SaveChangesAsync();
        return quiz.Sessions.OrderBy(s => s.Id).ToList();
    }

    /// <summary>Đặt cùng giờ mở, giờ đóng cho mọi đợt của bài kiểm tra (thêm đợt còn thiếu trước).</summary>
    public static async Task SetTimesAsync(AppDbContext db, long quizId, DateTime? openAt, DateTime? closeAt)
    {
        foreach (var session in await EnsureAsync(db, quizId)) (session.OpenAt, session.CloseAt) = (openAt, closeAt);
        await db.SaveChangesAsync();
    }

    /// <summary>Đợt của bài kiểm tra cho lớp của học sinh (lớp đang học); thêm đợt còn thiếu trước.</summary>
    public static async Task<long> ForStudentAsync(AppDbContext db, long quizId, long studentId)
    {
        await EnsureAsync(db, quizId);
        var classId = await db.Enrollments.Where(e => e.StudentId == studentId && e.Status == EnrollmentStatus.ACTIVE).Select(e => e.ClassId).SingleAsync();
        return await db.QuizSessions.Where(s => s.QuizId == quizId && s.AssignedLesson!.ClassId == classId).Select(s => s.Id).SingleAsync();
    }

    /// <summary>Mã bài kiểm tra của đợt duy nhất (bài học giao cho đúng một lớp).</summary>
    public static async Task<string?> SingleCodeAsync(AppDbContext db, long quizId) =>
        (await EnsureAsync(db, quizId)).Single().AccessCode;
}
