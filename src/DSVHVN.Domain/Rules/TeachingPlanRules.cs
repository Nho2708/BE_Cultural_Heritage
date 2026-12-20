namespace DSVHVN.Domain.Rules;

/// <summary>Quy tắc của kế hoạch dạy học và bài học đã giao cho lớp.</summary>
public static class TeachingPlanRules
{
    /// <summary>Giao một lần cho tối đa 60 lớp (đủ mọi lớp cùng khối của một trường).</summary>
    public const int MaxClassesPerAssign = 60;

    /// <summary>
    /// Em đã học xong bài (để mở bài sau có "phải học xong bài trước"): đã tới bước Nhận thẻ (cấp 1), hoặc bài có bài kiểm tra đã phát hành và em đã nộp hết,
    /// hoặc bài không có bài kiểm tra nào đã phát hành và em đã mở bài.
    /// </summary>
    public static bool IsDoneForNext(bool hasCompletionRow, int quizzesPublished, int quizzesDone, bool opened) =>
        AttemptRules.IsLessonCompleted(hasCompletionRow, quizzesPublished, quizzesDone) || (quizzesPublished == 0 && opened);

    /// <summary>Hạn học xong phải sau giờ mở (khi cả hai có giá trị).</summary>
    public static bool IsDueAfterOpen(DateTime? openAt, DateTime? dueAt) => openAt is null || dueAt is null || dueAt > openAt;
}
