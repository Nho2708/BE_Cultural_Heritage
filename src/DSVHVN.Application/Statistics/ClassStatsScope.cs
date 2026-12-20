using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Quizzes;

namespace DSVHVN.Application.Statistics;

/// <summary>
/// Phạm vi tính thống kê của một lớp: học sinh đang hoạt động (chưa xóa mềm, chưa vô hiệu) là thành viên của lớp (đang học hoặc đã học xong lớp, không gồm em
/// đã chuyển đi), và lượt đã nộp làm trong đợt kiểm tra của lớp (bài kiểm tra và bài học chưa xóa). Lượt đang làm dở không tính vào điểm và mức thành thạo.
/// </summary>
internal static class ClassStatsScope
{
    public static IQueryable<Domain.Classes.Student> ActiveStudents(this IAppDbContext db, long classId) =>
        db.MembersOf(classId);

    /// <summary>Mọi lượt (kể cả đang làm) của học sinh đang hoạt động ở bài kiểm tra của lớp.</summary>
    public static IQueryable<Attempt> AllAttempts(this IAppDbContext db, long classId) =>
        db.Attempts.Where(a => a.QuizSession!.AssignedLesson!.ClassId == classId && a.Student!.DeletedAt == null && a.Student.IsActive
                               && a.Quiz!.DeletedAt == null && a.Quiz.Lesson!.DeletedAt == null);

    /// <summary>Lượt đã nộp hoặc hết giờ tự nộp của học sinh đang hoạt động ở bài kiểm tra của lớp.</summary>
    public static IQueryable<Attempt> FinishedAttempts(this IAppDbContext db, long classId) =>
        db.AllAttempts(classId).Where(a => a.Status != AttemptStatus.IN_PROGRESS);

    /// <summary>Câu trả lời của các lượt đã nộp ở <see cref="FinishedAttempts"/>.</summary>
    public static IQueryable<AttemptAnswer> FinishedAnswers(this IAppDbContext db, long classId) =>
        db.AttemptAnswers.Where(a => a.Attempt!.Status != AttemptStatus.IN_PROGRESS
                                     && a.Attempt.QuizSession!.AssignedLesson!.ClassId == classId && a.Attempt.Student!.DeletedAt == null && a.Attempt.Student.IsActive
                                     && a.Attempt.Quiz!.DeletedAt == null && a.Attempt.Quiz.Lesson!.DeletedAt == null);
}
