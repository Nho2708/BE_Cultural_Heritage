using DSVHVN.Application.Models;
using DSVHVN.Domain.Enums;

namespace DSVHVN.Application.Reconstructions;

// ---- Thẩm định sự kiện ----

/// <summary>Ghi một lần thẩm định sự kiện. <c>VerifiedAt</c> để trống là lúc ghi. Kết quả khác "Đã xác nhận" bắt buộc ghi chú; "Đã xác nhận" bắt buộc ít nhất một nguồn đối chiếu.</summary>
public sealed record CreateVerificationRequest(
    string? ReviewerName,
    VerificationResult? Result,
    string? Note,
    DateTime? VerifiedAt,
    IReadOnlyList<long>? ReferenceIds);

/// <summary>Nguồn tham chiếu (của di sản) mà người thẩm định đã đối chiếu.</summary>
public sealed record VerificationReferenceDto(long Id, string? Title, string? Url, string? SourceType);

/// <summary>Một lần thẩm định trong lịch sử của sự kiện.</summary>
public sealed record EventVerificationDto(
    long Id,
    long EventId,
    string ReviewerName,
    VerificationResult Result,
    string ResultLabel,
    string? Note,
    DateTime VerifiedAt,
    DateTime? CreatedAt,
    long RecordedBy,
    string? RecorderName,
    IReadOnlyList<VerificationReferenceDto> References);

/// <summary>Lần thẩm định mới nhất của sự kiện (trạng thái của sự kiện).</summary>
public sealed record VerificationSummaryDto(long Id, VerificationResult Result, string ResultLabel, string ReviewerName, DateTime VerifiedAt);

/// <summary>
/// Sự kiện của di sản kèm trạng thái thẩm định cho tab Dòng thời gian: <c>Latest</c> null là chưa thẩm định; <c>ReconstructionCount</c> là số hồ sơ dựng 3D (chưa xóa) đang dùng sự kiện.
/// </summary>
public sealed record HeritageEventVerificationDto(
    long EventId,
    string? EventName,
    long TimelineId,
    string? TimelineName,
    int StartYear,
    string TimeText,
    VerificationSummaryDto? Latest,
    int VerificationCount,
    int ReconstructionCount);

// ---- Hồ sơ dựng mô hình 3D ----

public sealed record ReconstructionListQuery(long? HeritageId, ReconstructionStatus? Status, string? Keyword, int? Page, int? PageSize);

/// <summary>Lập hồ sơ: di sản, tên, thời điểm dựng, cách dựng; tùy chọn ghi chú, sự kiện căn cứ. Khuôn mẫu chọn sau, ở bước gắn kết quả.</summary>
public sealed record CreateReconstructionRequest(
    long? HeritageId,
    string? Title,
    string? TargetPeriod,
    ReconstructionMethod? Method,
    string? Note = null,
    IReadOnlyList<long>? EventIds = null);

/// <summary>Sửa tên, thời điểm dựng, ghi chú (thay cả). Cách dựng không đổi được: lập hồ sơ mới.</summary>
public sealed record UpdateReconstructionRequest(string? Title, string? TargetPeriod, string? Note);

public sealed record LinkEventsRequest(IReadOnlyList<long>? EventIds);

/// <summary>Thêm tư liệu bằng đường dẫn nguồn (tệp thì tải ở <c>materials/upload</c>).</summary>
public sealed record MaterialRequest(
    MaterialType? MaterialType,
    string? Title,
    string? SourceUrl,
    string? SourceName = null,
    string? LicenseName = null,
    string? Note = null);

public sealed record AddStepRequest(string? Name, string? Note = null);

/// <summary>Sửa một bước (thay cả). Trạng thái chỉ đổi được khi hồ sơ đang dựng.</summary>
public sealed record UpdateStepRequest(string? Name, StepStatus? Status, string? Note, string? ResultImageUrl);

/// <summary>Gắn mô hình 3D (bản nháp của cùng di sản, đúng định dạng của cách dựng: Three.js với khuôn mẫu, <c>.glb</c> với hai cách còn lại) làm kết quả; <c>HeritageModelId</c> null là gỡ.</summary>
public sealed record AttachModelRequest(long? HeritageModelId);

/// <summary>
/// Kết quả của cách dựng từ khuôn mẫu: cấu hình Three.js (đối tượng JSON có <c>template</c> thuộc danh sách khuôn mẫu) và ghi công như mọi mô hình 3D.
/// Hệ thống tạo mô hình bản nháp, hoặc sửa mô hình đang gắn. <c>Title</c> trống thì lấy tên hồ sơ.
/// </summary>
public sealed record TemplateRequest(
    string? SceneConfigJson,
    string? Title,
    string? Author,
    string? License,
    string? LicenseUrl = null,
    string? SourceUrl = null);

/// <summary>Ghi chú khi chuyển giai đoạn: bắt buộc khi trả lại, tùy chọn khi hủy.</summary>
public sealed record TransitionRequest(string? Note);

/// <summary>Khuôn mẫu kiến trúc có trong trình dựng 3D theo tham số của web học tập.</summary>
public sealed record ReconstructionTemplateDto(string Key, string Name);

/// <summary>
/// Dòng danh sách hồ sơ. <c>AttentionCount</c>: số sự kiện căn cứ có lần thẩm định mới nhất không còn là "Đã xác nhận" sau khi hồ sơ đã qua giai đoạn thu thập
/// (hồ sơ không tự gỡ xuất bản, chỉ báo để quản trị xem lại).
/// </summary>
public sealed record ReconstructionListItemDto(
    long Id,
    long HeritageId,
    string? HeritageName,
    string? HeritageSlug,
    string Title,
    string TargetPeriod,
    ReconstructionMethod Method,
    string MethodLabel,
    ReconstructionStatus Status,
    string StatusLabel,
    int EventCount,
    int MaterialCount,
    int StepCount,
    int StepsDone,
    bool HasResult,
    int AttentionCount,
    DateTime? CreatedAt,
    DateTime? UpdatedAt,
    DateTime? PublishedAt,
    long? ReviewedBy,
    string? ReviewerName,
    DateTime? ReviewedAt);

/// <summary>Sự kiện căn cứ của hồ sơ. <c>Confirmed</c>: lần thẩm định mới nhất là "Đã xác nhận". <c>NeedsAttention</c>: không còn xác nhận khi hồ sơ đã qua giai đoạn thu thập.</summary>
public sealed record ReconstructionEventDto(
    long EventId,
    string? Name,
    long TimelineId,
    string? TimelineName,
    int StartYear,
    string TimeText,
    VerificationSummaryDto? Latest,
    bool Confirmed,
    bool NeedsAttention);

/// <summary>Tư liệu. <c>PreviewUrl</c> là ảnh thu nhỏ của ảnh đã tải lên; <c>IsPdf</c> true khi tệp là PDF.</summary>
public sealed record ReconstructionMaterialDto(
    long Id,
    MaterialType MaterialType,
    string MaterialTypeLabel,
    string Title,
    string? FileUrl,
    string? PreviewUrl,
    bool IsPdf,
    string? SourceUrl,
    string? SourceName,
    string? LicenseName,
    string? Note,
    DateTime? CreatedAt);

public sealed record ReconstructionStepDto(
    long Id,
    int SortOrder,
    string Name,
    StepStatus Status,
    string StatusLabel,
    string? ResultImageUrl,
    string? Note,
    DateTime? CompletedAt);

/// <summary>Điều kiện chuyển giai đoạn: danh sách lý do còn thiếu (rỗng là chuyển được), để giao diện hiện trước khi bấm.</summary>
public sealed record ReconstructionReadinessDto(
    IReadOnlyList<string> StartModeling,
    IReadOnlyList<string> SubmitForReview,
    IReadOnlyList<string> Publish);

/// <summary>
/// Chi tiết hồ sơ theo ba giai đoạn: căn cứ (sự kiện, tư liệu), dựng (bước, kết quả), duyệt và xuất bản. <c>ReviewedBy</c>, <c>ReviewedAt</c>: quyết định duyệt gần nhất
/// (xuất bản hoặc trả lại). <c>CanReview</c>: người đang xem không phải người lập nên được duyệt hồ sơ này (không phụ thuộc giai đoạn).
/// </summary>
public sealed record ReconstructionDetailDto(
    long Id,
    long HeritageId,
    string? HeritageName,
    string? HeritageSlug,
    string Title,
    string TargetPeriod,
    ReconstructionMethod Method,
    string MethodLabel,
    ReconstructionStatus Status,
    string StatusLabel,
    string? Note,
    string? StatusNote,
    HeritageModelDto? Model,
    long CreatedBy,
    string? CreatorName,
    DateTime? CreatedAt,
    DateTime? UpdatedAt,
    DateTime? PublishedAt,
    long? ReviewedBy,
    string? ReviewerName,
    DateTime? ReviewedAt,
    bool CanReview,
    int AttentionCount,
    IReadOnlyList<ReconstructionEventDto> Events,
    IReadOnlyList<ReconstructionMaterialDto> Materials,
    IReadOnlyList<ReconstructionStepDto> Steps,
    ReconstructionReadinessDto Readiness);
