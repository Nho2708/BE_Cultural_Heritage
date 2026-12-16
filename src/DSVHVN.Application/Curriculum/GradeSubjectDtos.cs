using DSVHVN.Application.Common;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Rules;
using FluentValidation;

namespace DSVHVN.Application.Curriculum;

// Danh mục khối và môn học: mọi nhân viên đã đăng nhập đọc danh mục (khối kèm môn của khối); quản trị hệ thống thêm, sửa, ngừng dùng môn
// và gắn, bỏ môn cho khối.

/// <summary>
/// Một môn của khối trong danh mục. <c>Id</c> là mã môn của khối (gửi lên ở <c>gradeSubjectId</c> khi thêm chủ đề chương trình).
/// <c>IsActive</c> là trạng thái của liên kết khối - môn, <c>SubjectIsActive</c> là trạng thái của môn học; chỉ khi cả hai đang dùng thì giáo viên mới thấy.
/// <c>TopicCount</c> đếm chủ đề chương trình đang dùng của môn này ở khối này.
/// </summary>
public sealed record GradeSubjectItemDto(int Id, int SubjectId, string SubjectName, bool IsActive, bool SubjectIsActive, int TopicCount);

/// <summary>Một khối trong danh mục: số khối, tên ("Khối 6"), cấp học và các môn của khối theo thứ tự hiển thị của môn.</summary>
public sealed record GradeCatalogItemDto(int Id, string Name, int SchoolLevel, string SchoolLevelName, IReadOnlyList<GradeSubjectItemDto> Subjects);

/// <summary>Danh mục đủ 12 khối, từ khối 1 đến khối 12.</summary>
public sealed record GradeCatalogDto(IReadOnlyList<GradeCatalogItemDto> Items);

/// <summary>Môn học ở màn hình Khối và môn học của quản trị hệ thống: các khối đang gắn môn (liên kết đang dùng) và số chủ đề chương trình của môn.</summary>
public sealed record AdminSubjectDto(
    int Id,
    string Name,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<int> Grades,
    int TopicCount,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record AdminSubjectListDto(IReadOnlyList<AdminSubjectDto> Items);

/// <summary>Thêm hoặc sửa môn học: tên đúng văn bản chương trình (bắt buộc, tối đa 100 ký tự), thứ tự hiển thị (bỏ trống khi thêm thì xếp cuối, khi sửa thì giữ nguyên).</summary>
public sealed record SubjectRequest(string? Name, int? SortOrder);

/// <summary>Gắn môn cho khối: khối 1-12 và mã môn học đang dùng.</summary>
public sealed record GradeSubjectRequest(int? GradeId, int? SubjectId);

/// <summary>Một liên kết khối - môn sau khi gắn, bỏ hoặc gắn lại.</summary>
public sealed record GradeSubjectDto(int Id, int GradeId, string GradeName, int SubjectId, string SubjectName, bool IsActive, bool SubjectIsActive);

public sealed class SubjectRequestValidator : AbstractValidator<SubjectRequest>
{
    public SubjectRequestValidator()
    {
        RuleFor(x => x.Name).RequiredText("tên môn học", "Tên môn học", GradeSubjectRules.SubjectNameMaxLength);

        var orderInvalid = Messages.Invalid("Thứ tự", "phải là số nguyên từ 0 đến 1.000.000");
        RuleFor(x => x.SortOrder).InclusiveBetween(0, GradeSubjectRules.MaxSortOrder)
            .When(x => x.SortOrder is not null)
            .WithErrorCode(orderInvalid.Code).WithMessage(orderInvalid.Text);
    }
}

public sealed class GradeSubjectRequestValidator : AbstractValidator<GradeSubjectRequest>
{
    public GradeSubjectRequestValidator()
    {
        var gradeRequired = Messages.Required("khối");
        var gradeInvalid = Messages.Invalid("Khối", $"phải là số nguyên từ {SchoolClass.MinGrade} đến {SchoolClass.MaxGrade}");
        RuleFor(x => x.GradeId).Cascade(CascadeMode.Stop)
            .NotNull().WithErrorCode(gradeRequired.Code).WithMessage(gradeRequired.Text)
            .Must(g => GradeSubjectRules.IsValidGrade(g!.Value)).WithErrorCode(gradeInvalid.Code).WithMessage(gradeInvalid.Text);

        var subjectRequired = Messages.Required("môn học");
        var subjectInvalid = Messages.Invalid("Môn học", "phải là mã môn học hợp lệ");
        RuleFor(x => x.SubjectId).Cascade(CascadeMode.Stop)
            .NotNull().WithErrorCode(subjectRequired.Code).WithMessage(subjectRequired.Text)
            .GreaterThan(0).WithErrorCode(subjectInvalid.Code).WithMessage(subjectInvalid.Text);
    }
}
