using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using FluentValidation;

namespace DSVHVN.Application.Lessons;

// ---- Giao bài cho lớp ----

/// <summary>
/// Giao một bài học đã xuất bản cho một hoặc nhiều lớp (1-60 lớp). <c>OpenAt</c> để trống là mở ngay; <c>DueAt</c> là hạn học xong (chỉ để nhắc), phải sau giờ mở.
/// Giờ gửi kèm múi giờ hoặc giờ UTC như giờ của bài kiểm tra.
/// </summary>
public sealed record AssignLessonRequest(IReadOnlyList<long>? ClassIds, DateTime? OpenAt = null, DateTime? DueAt = null);

/// <summary>Sửa giờ mở và hạn học xong của bài đã giao cho một lớp; để trống là bỏ giờ (mở ngay, không hạn).</summary>
public sealed record UpdateAssignedLessonRequest(DateTime? OpenAt, DateTime? DueAt);

/// <summary>
/// Một lớp đã được giao bài: mã bài học riêng của lớp và đường dẫn mở bài, giờ mở, hạn, người giao, lần gửi thông báo gần nhất, sĩ số đang hoạt động và số em đã mở bài.
/// <c>CanManage</c> bật khi người xem đang dạy lớp đó (sửa giờ, rút bài, gửi thông báo được).
/// </summary>
public sealed record AssignedLessonDto(
    long Id,
    long PlannedLessonId,
    long TeachingPlanId,
    long LessonId,
    long ClassId,
    string? ClassName,
    int Grade,
    long SchoolYearId,
    string? SchoolYearName,
    string? AccessCode,
    string? AccessPath,
    DateTime? OpenAt,
    DateTime? DueAt,
    long AssignedBy,
    string? AssignedByName,
    DateTime AssignedAt,
    DateTime? NotifiedAt,
    int StudentCount,
    int OpenedCount,
    bool CanManage);

/// <summary>Kết quả giao bài: các lớp vừa giao (mỗi lớp một mã), mọi lớp đang được giao bài này và câu thông báo.</summary>
public sealed record AssignLessonResultDto(IReadOnlyList<AssignedLessonDto> Assigned, IReadOnlyList<AssignedLessonDto> Assignments, string Message);

public sealed record AssignedLessonListDto(IReadOnlyList<AssignedLessonDto> Items);

// ---- Kế hoạch dạy học ----

/// <summary>Đổi thứ tự bài trong kế hoạch: toàn bộ mã bài trong kế hoạch (<c>planned_lessons.id</c>) theo thứ tự mới, đủ và không trùng.</summary>
public sealed record ReorderTeachingPlanRequest(IReadOnlyList<long>? PlannedLessonIds);

/// <summary>Bật/tắt "Phải học xong bài trước" của một bài trong kế hoạch.</summary>
public sealed record UpdatePlannedLessonRequest(bool? RequiresPrevious);

/// <summary>Một kế hoạch trong danh sách: năm học, môn của khối, số bài, số lớp đang được giao bài của kế hoạch.</summary>
public sealed record TeachingPlanRowDto(
    long Id,
    long SchoolYearId,
    string? SchoolYearName,
    SchoolYearStatus SchoolYearStatus,
    int GradeSubjectId,
    int Grade,
    string? SubjectName,
    int LessonCount,
    int ClassCount,
    DateTime? UpdatedAt);

public sealed record TeachingPlanListDto(IReadOnlyList<TeachingPlanRowDto> Items);

/// <summary>Lớp cùng khối, cùng năm học mà người xem đang dạy: các lớp chọn được trong hộp "Giao cho lớp" từ kế hoạch.</summary>
public sealed record PlanClassDto(long Id, string? Name, int ActiveStudents);

/// <summary>
/// Một bài trong kế hoạch theo thứ tự: bài học (tiêu đề, trạng thái, người soạn), "phải học xong bài trước" và các lớp đã được giao.
/// <c>IsMine</c> bật khi người xem là người soạn bài.
/// </summary>
public sealed record PlannedLessonDto(
    long Id,
    long LessonId,
    string? Title,
    ContentStatus? Status,
    long TeacherId,
    string? TeacherName,
    bool IsMine,
    int SortOrder,
    bool RequiresPrevious,
    IReadOnlyList<AssignedLessonDto> Assignments);

/// <summary>
/// Kế hoạch dạy học của một môn của khối trong một năm học. <c>Id</c> null khi chưa có (chưa giao bài nào của môn đó trong năm học): danh sách bài rỗng.
/// <c>CanEdit</c> bật khi người xem dạy ít nhất một lớp cùng khối trong năm học (đổi thứ tự, bật/tắt bài trước được).
/// </summary>
public sealed record TeachingPlanDto(
    long? Id,
    long SchoolYearId,
    string? SchoolYearName,
    SchoolYearStatus SchoolYearStatus,
    int GradeSubjectId,
    int Grade,
    string? SubjectName,
    bool CanEdit,
    IReadOnlyList<PlannedLessonDto> Lessons,
    IReadOnlyList<PlanClassDto> MyClasses);

// ---- Kiểm dữ liệu vào ----

public sealed class AssignLessonRequestValidator : AbstractValidator<AssignLessonRequest>
{
    public AssignLessonRequestValidator()
    {
        var required = Messages.Required("lớp được giao");
        RuleFor(x => x.ClassIds).Must(ids => ids is { Count: > 0 }).WithErrorCode(required.Code).WithMessage(required.Text);
        RuleFor(x => x.ClassIds).Must(ids => ids is null || ids.Count <= TeachingPlanRules.MaxClassesPerAssign)
            .WithAppMessage(Messages.Invalid("Lớp được giao", $"tối đa {TeachingPlanRules.MaxClassesPerAssign} lớp một lần"));
        RuleFor(x => x.DueAt).Must((x, due) => TeachingPlanRules.IsDueAfterOpen(ToUtc(x.OpenAt), ToUtc(due)))
            .WithAppMessage(Messages.Invalid("Hạn học xong", "phải sau giờ mở bài"));
    }

    internal static DateTime? ToUtc(DateTime? value) => value is { } v ? QuizRules.ToUtc(v) : null;
}

public sealed class UpdateAssignedLessonRequestValidator : AbstractValidator<UpdateAssignedLessonRequest>
{
    public UpdateAssignedLessonRequestValidator() =>
        RuleFor(x => x.DueAt).Must((x, due) => TeachingPlanRules.IsDueAfterOpen(AssignLessonRequestValidator.ToUtc(x.OpenAt), AssignLessonRequestValidator.ToUtc(due)))
            .WithAppMessage(Messages.Invalid("Hạn học xong", "phải sau giờ mở bài"));
}

public sealed class ReorderTeachingPlanRequestValidator : AbstractValidator<ReorderTeachingPlanRequest>
{
    public ReorderTeachingPlanRequestValidator()
    {
        var required = Messages.Required("thứ tự bài trong kế hoạch");
        RuleFor(x => x.PlannedLessonIds).Must(ids => ids is { Count: > 0 }).WithErrorCode(required.Code).WithMessage(required.Text);
        RuleFor(x => x.PlannedLessonIds).Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
            .WithAppMessage(Messages.Invalid("Thứ tự bài", "mỗi bài chỉ xuất hiện một lần"));
    }
}

public sealed class UpdatePlannedLessonRequestValidator : AbstractValidator<UpdatePlannedLessonRequest>
{
    public UpdatePlannedLessonRequestValidator()
    {
        var required = Messages.Required("lựa chọn \"Phải học xong bài trước\"");
        RuleFor(x => x.RequiresPrevious).NotNull().WithErrorCode(required.Code).WithMessage(required.Text);
    }
}
