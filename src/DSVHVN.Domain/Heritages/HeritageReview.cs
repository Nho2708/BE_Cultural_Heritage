using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Identity;

namespace DSVHVN.Domain.Heritages;

/// <summary>
/// Bảng <c>heritage_reviews</c>: một lượt thẩm định hồ sơ di sản. Mỗi phiên bản nội dung có tối đa một lượt cho mỗi loại (chuyên môn, bản quyền).
/// Không sửa, không xóa.
/// </summary>
public class HeritageReview
{
    public long Id { get; set; }

    public long HeritageId { get; set; }
    public Heritage? Heritage { get; set; }

    /// <summary>Phiên bản nội dung được thẩm định (<see cref="Heritage.ContentVersion"/> lúc thẩm định).</summary>
    public int Version { get; set; }

    public HeritageReviewKind Kind { get; set; }

    public HeritageReviewDecision Decision { get; set; }

    /// <summary>Lý do; bắt buộc khi yêu cầu sửa hoặc từ chối.</summary>
    public string? Reason { get; set; }

    public long ReviewedBy { get; set; }
    public User? Reviewer { get; set; }

    /// <summary>Đơn vị của người thẩm định, ví dụ "Khoa Lịch sử, Trường Đại học Sư phạm".</summary>
    public string ReviewerUnit { get; set; } = string.Empty;

    public DateTime ReviewedAt { get; set; }
}

/// <summary>
/// Bảng <c>heritage_teaching_approvals</c>: cấp học được dùng di sản để dạy (1, 2, 3), cấp cho một phiên bản nội dung. Nộp phiên bản mới thì phép cũ hết hiệu lực.
/// Phiên bản 0 không có người cấp là di sản đã xuất bản trước khi có quy trình thẩm định.
/// </summary>
public class HeritageTeachingApproval
{
    public long HeritageId { get; set; }
    public Heritage? Heritage { get; set; }

    public int Version { get; set; }

    public byte Level { get; set; }

    public long? ApprovedBy { get; set; }
    public User? Approver { get; set; }

    public DateTime ApprovedAt { get; set; }
}
