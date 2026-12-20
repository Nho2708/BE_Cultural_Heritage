using DSVHVN.Domain.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Organizations;

namespace DSVHVN.Domain.Classes;

/// <summary>
/// Bảng <c>school_years</c>: năm học của một trường, do quản trị trường tạo. Tên dạng YYYY-YYYY gồm hai năm liên tiếp (CHECK),
/// ngày kết thúc sau ngày bắt đầu (CHECK), (trường, tên) không trùng. Lớp học thuộc một năm học; chỉ năm học đang mở
/// (<see cref="SchoolYearStatus.ACTIVE"/>) nhận lớp mới, năm học đã đóng giữ nguyên các lớp cũ.
/// </summary>
public class SchoolYear : IHasCreatedAt, IHasUpdatedAt
{
    public long Id { get; set; }

    public long OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    /// <summary>Tên năm học, ví dụ 2026-2027.</summary>
    public string Name { get; set; } = string.Empty;

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    public SchoolYearStatus Status { get; set; } = SchoolYearStatus.ACTIVE;

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
