using DSVHVN.Domain.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Identity;

namespace DSVHVN.Domain.Heritages;

// Thẩm định sự kiện và hồ sơ dựng mô hình 3D, thêm theo góp ý của hội đồng: sự kiện của dòng thời gian phải được người thẩm định xác nhận trước khi dùng,
// và việc dựng lại một di sản bằng 3D đi theo một hồ sơ truy được nguồn (sự kiện đã xác nhận, tư liệu, các bước, mô hình kết quả).

/// <summary>
/// Bảng <c>event_verifications</c>: một lần thẩm định sự kiện. Người thẩm định là chuyên gia ngoài hệ thống, quản trị hệ thống ghi hộ tên
/// (<see cref="ReviewerName"/>) và là người ghi (<see cref="RecordedBy"/>). Không sửa, không xóa: lần thẩm định mới nhất (theo <see cref="VerifiedAt"/>, rồi theo id)
/// là trạng thái của sự kiện.
/// </summary>
public class EventVerification : IHasCreatedAt
{
    public long Id { get; set; }

    public long EventId { get; set; }
    public TimelineEvent? Event { get; set; }

    public string ReviewerName { get; set; } = string.Empty;

    public long RecordedBy { get; set; }
    public User? Recorder { get; set; }

    public VerificationResult Result { get; set; }

    public string? Note { get; set; }

    /// <summary>Ngày giờ người thẩm định cho kết quả (có thể trước lúc ghi vào hệ thống).</summary>
    public DateTime VerifiedAt { get; set; }

    public DateTime? CreatedAt { get; set; }

    public List<EventVerificationReference> References { get; set; } = [];
}

/// <summary>Bảng <c>event_verification_references</c>: nguồn tham chiếu của di sản mà người thẩm định đã đối chiếu.</summary>
public class EventVerificationReference
{
    public long VerificationId { get; set; }
    public EventVerification? Verification { get; set; }

    public long ReferenceId { get; set; }
    public HeritageReference? Reference { get; set; }
}

/// <summary>
/// Bảng <c>reconstructions</c>: hồ sơ dựng mô hình 3D của một di sản tại một thời điểm (<see cref="TargetPeriod"/>). Đi qua ba giai đoạn: thu thập (sự kiện đã xác nhận,
/// tư liệu), dựng (các bước theo cách dựng), duyệt rồi xuất bản. Kết quả luôn là một mô hình 3D của di sản (<see cref="HeritageModelId"/>): tệp <c>.glb</c> với cách
/// chụp ảnh và dựng tay, mô hình Three.js (khuôn mẫu kiến trúc cùng tham số) với cách dựng từ khuôn mẫu.
/// </summary>
public class Reconstruction : IHasCreatedAt, IHasUpdatedAt, ISoftDeletable
{
    public long Id { get; set; }

    public long HeritageId { get; set; }
    public Heritage? Heritage { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Thời điểm dựng lại, ví dụ "Thời Lý, thế kỷ XI".</summary>
    public string TargetPeriod { get; set; } = string.Empty;

    public ReconstructionMethod Method { get; set; }

    public ReconstructionStatus Status { get; set; }

    /// <summary>Mô hình kết quả (bản nháp khi đang dựng, được hiện khi hồ sơ xuất bản).</summary>
    public long? HeritageModelId { get; set; }
    public HeritageModel? HeritageModel { get; set; }

    public string? Note { get; set; }

    /// <summary>Ghi chú của lần chuyển giai đoạn gần nhất có lý do: trả lại từ chờ duyệt về đang dựng, hoặc hủy hồ sơ.</summary>
    public string? StatusNote { get; set; }

    public long CreatedBy { get; set; }
    public User? Creator { get; set; }

    /// <summary>Người quyết định duyệt gần nhất (xuất bản hoặc trả lại); phải khác người lập hồ sơ. Null khi chưa ai duyệt.</summary>
    public long? ReviewedBy { get; set; }
    public User? Reviewer { get; set; }

    /// <summary>Thời điểm của quyết định duyệt gần nhất; có cùng <see cref="ReviewedBy"/>.</summary>
    public DateTime? ReviewedAt { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public List<ReconstructionEvent> Events { get; set; } = [];
    public List<ReconstructionMaterial> Materials { get; set; } = [];
    public List<ReconstructionStep> Steps { get; set; } = [];
}

/// <summary>Bảng <c>reconstruction_events</c>: sự kiện (cùng di sản) làm căn cứ cho hồ sơ.</summary>
public class ReconstructionEvent
{
    public long ReconstructionId { get; set; }
    public Reconstruction? Reconstruction { get; set; }

    public long EventId { get; set; }
    public TimelineEvent? Event { get; set; }
}

/// <summary>Bảng <c>reconstruction_materials</c>: tư liệu của hồ sơ (bản đồ, bản vẽ, ảnh, văn bản); có tệp trong kho, đường dẫn nguồn, hoặc cả hai.</summary>
public class ReconstructionMaterial : IHasCreatedAt
{
    public long Id { get; set; }

    public long ReconstructionId { get; set; }
    public Reconstruction? Reconstruction { get; set; }

    public MaterialType MaterialType { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? FileUrl { get; set; }

    public string? SourceUrl { get; set; }

    public string? SourceName { get; set; }

    public string? LicenseName { get; set; }

    public string? Note { get; set; }

    public DateTime? CreatedAt { get; set; }
}

/// <summary>Bảng <c>reconstruction_steps</c>: một bước dựng; hệ thống tạo sẵn các bước theo cách dựng, quản trị thêm, sửa, xóa được khi chưa chờ duyệt.</summary>
public class ReconstructionStep
{
    public long Id { get; set; }

    public long ReconstructionId { get; set; }
    public Reconstruction? Reconstruction { get; set; }

    public int SortOrder { get; set; }

    public string Name { get; set; } = string.Empty;

    public StepStatus Status { get; set; }

    /// <summary>Ảnh chụp kết quả của bước.</summary>
    public string? ResultImageUrl { get; set; }

    /// <summary>Ghi chú; phần không có tư liệu phải ghi là phỏng dựng.</summary>
    public string? Note { get; set; }

    public DateTime? CompletedAt { get; set; }
}
