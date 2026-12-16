using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;

namespace DSVHVN.Application.Classes;

/// <summary>
/// Biểu mẫu tạo và sửa lớp (màn hình Lớp học): tên lớp, khối lớp 1-12 (bắt buộc), năm học của trường (mã năm học, bắt buộc; tạo lớp chỉ trong năm học đang mở).
/// <see cref="ConfirmLevelChange"/> là lời xác nhận của giáo viên khi sửa khối lớp sang cấp khác trong lúc lớp đã có bài học.
/// </summary>
public sealed record ClassRequest(string? Name, int? Grade, long? SchoolYearId, bool ConfirmLevelChange = false);

/// <summary>Lọc danh sách lớp: từ khóa trong tên, năm học theo tên (<c>SchoolYear</c>, dạng 2026-2027) hoặc theo mã (<c>SchoolYearId</c>), khối.</summary>
public sealed record ClassListQuery(string? Keyword, string? SchoolYear, int? Grade, int? Page, int? PageSize, long? SchoolYearId = null);

/// <summary>
/// Dòng và chi tiết lớp. Cấp học suy từ khối lớp, không lưu. Sĩ số tính học sinh đang hoạt động (chưa xóa, chưa vô hiệu).
/// <c>SchoolYear</c> là tên năm học (lấy từ bảng năm học), <c>SchoolYearId</c> và <c>SchoolYearStatus</c> là mã và trạng thái của năm học đó.
/// </summary>
public sealed record ClassDto(
    long Id,
    string? Name,
    int Grade,
    int SchoolLevel,
    string SchoolLevelName,
    string? SchoolYear,
    int ActiveStudentCount,
    int MaxStudents,
    int LessonCount,
    int NeverLoggedInCount,
    DateTime? CreatedAt,
    long SchoolYearId,
    SchoolYearStatus? SchoolYearStatus)
{
    /// <summary>Lớp phải nạp kèm năm học (<see cref="SchoolClass.SchoolYear"/>) để có tên và trạng thái năm học.</summary>
    public static ClassDto From(SchoolClass c, int activeStudents, int lessons, int neverLoggedIn)
    {
        var level = SchoolClass.SchoolLevelOf(c.Grade);
        return new ClassDto(c.Id, c.Name, c.Grade, level, SchoolLevels.NameOf(level), c.SchoolYear?.Name, activeStudents,
            ClassRules.MaxActiveStudents, lessons, neverLoggedIn, c.CreatedAt, c.SchoolYearId, c.SchoolYear?.Status);
    }
}

public sealed record ClassPageDto(IReadOnlyList<ClassDto> Items, int Page, int PageSize, int TotalItems, int TotalPages);

/// <summary>Số liệu tổng hợp của trường cho quản trị trường: chỉ có số đếm, không có danh sách lớp hay học sinh.</summary>
public sealed record SchoolSummaryDto(int ClassCount, int ActiveStudentCount, IReadOnlyList<SchoolLevelSummaryDto> Levels);

public sealed record SchoolLevelSummaryDto(int SchoolLevel, string SchoolLevelName, int ClassCount, int ActiveStudentCount);
