using DSVHVN.Domain.Enums;

namespace DSVHVN.Application.Resources;

/// <summary>Nguồn của học liệu: dòng media của di sản hay sự kiện, mô hình 3D của di sản, hoặc tệp tải lên.</summary>
public enum LearningResourceSource
{
    MEDIA,
    MODEL,
    FILE,
}

/// <summary>
/// Học liệu cho giáo viên và quản trị hệ thống: loại, nguồn, đường dẫn phát (<see cref="Url"/>) và ảnh xem trước (<see cref="PosterUrl"/>), chữ thay thế,
/// ghi công, đoạn phát, góc nhìn 3D. <see cref="Embed"/> true khi đường dẫn là trang nhúng (vd video YouTube của thư viện di sản) chứ không phải tệp phát trực tiếp.
/// <see cref="HeritageId"/> là di sản của nguồn (null với tệp tải lên). <see cref="Available"/> false khi mô hình 3D nguồn đã bị gỡ hoặc ẩn: học sinh không còn thấy học liệu này.
/// <see cref="CanEdit"/>: người xem sửa được (là người tạo, học liệu chưa xóa, chưa nằm trong câu hỏi của bài kiểm tra).
/// </summary>
public sealed record LearningResourceDto(
    long Id,
    LearningResourceType Type,
    string TypeName,
    LearningResourceSource Source,
    long? MediaId,
    long? HeritageModelId,
    long? HeritageId,
    string? HeritageName,
    string Title,
    string? AltText,
    string? Credit,
    string? Url,
    string? PosterUrl,
    bool Embed,
    int? StartSecond,
    int? EndSecond,
    string? CameraOrbit,
    long? OrganizationId,
    bool IsShared,
    long CreatedBy,
    string? CreatorName,
    bool IsMine,
    bool IsDeleted,
    bool Available,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    /// <summary>Số câu hỏi (chưa xóa) đang gắn học liệu; chỉ có ở thư viện học liệu, nơi khác là 0.</summary>
    public int QuestionCount { get; init; }

    /// <summary>Số phần bài học (của bài chưa xóa) đang gắn học liệu; chỉ có ở thư viện học liệu.</summary>
    public int SectionCount { get; init; }

    /// <summary>Đang nằm trong câu hỏi của bài kiểm tra: chỉ đọc (học sinh đã hoặc sẽ làm bài với học liệu này).</summary>
    public bool InQuiz { get; init; }

    public bool CanEdit { get; init; }

    /// <summary>Định dạng của mô hình 3D nguồn (GLB, THREEJS); null với loại khác.</summary>
    public ModelFormat? FileFormat { get; init; }

    /// <summary>Cấu hình của mô hình Three.js để dựng trực tiếp (khi đó <see cref="Url"/> không phải tệp tải được); null với mô hình <c>.glb</c> và loại khác.</summary>
    public string? SceneConfigJson { get; init; }
}

/// <summary>
/// Học liệu như học sinh thấy trong câu hỏi (lúc làm bài, lúc xem lại) và trong phần bài học: loại, đường dẫn (cùng cách phục vụ như ảnh và mô hình 3D khác),
/// ảnh xem trước, chữ thay thế, đoạn phát (giây), góc nhìn 3D theo cú pháp <c>camera-orbit</c>, tiêu đề, ghi công. <see cref="Embed"/> true khi đường dẫn là trang nhúng.
/// Mô hình 3D có <see cref="FileFormat"/>; mô hình Three.js dựng từ <see cref="SceneConfigJson"/>, không tải tệp ở <see cref="Url"/>.
/// </summary>
public sealed record StudentResourceDto(
    long Id,
    LearningResourceType Type,
    string Url,
    string? PosterUrl,
    string? AltText,
    int? StartSecond,
    int? EndSecond,
    string? CameraOrbit,
    string Title,
    string? Credit,
    bool Embed,
    ModelFormat? FileFormat = null,
    string? SceneConfigJson = null);

/// <summary>
/// Tạo học liệu từ một nguồn của di sản: đúng một trong <see cref="MediaId"/> (ảnh, âm thanh, video của di sản hoặc sự kiện; loại học liệu theo loại của nguồn)
/// và <see cref="HeritageModelId"/> (mô hình 3D đang xuất bản). <see cref="Title"/> để trống thì lấy chú thích của ảnh hoặc tên mô hình.
/// </summary>
public sealed record CreateResourceRequest(
    long? MediaId,
    long? HeritageModelId,
    string? Title,
    string? AltText,
    int? StartSecond,
    int? EndSecond,
    string? CameraOrbit);

/// <summary>Sửa học liệu (thay cả các trường): tiêu đề, chữ thay thế, ghi công (chỉ tệp tải lên), đoạn phát (âm thanh, video), góc nhìn (mô hình 3D).</summary>
public sealed record UpdateResourceRequest(
    string? Title,
    string? AltText,
    int? StartSecond,
    int? EndSecond,
    string? CameraOrbit,
    string? Credit = null);

/// <summary>Thông tin kèm tệp tải lên. <see cref="Type"/> để trống thì máy chủ nhận ra từ nội dung tệp (ảnh, âm thanh, video).</summary>
public sealed record UploadResourceRequest(
    LearningResourceType? Type,
    string? Title,
    string? AltText,
    string? Credit,
    int? StartSecond,
    int? EndSecond);

/// <summary>Lọc thư viện học liệu của trường: theo di sản của nguồn, loại, của tôi, từ khóa trong tiêu đề.</summary>
public sealed record ResourceListQuery(
    long? HeritageId = null,
    LearningResourceType? Type = null,
    bool? Mine = null,
    string? Keyword = null,
    int? Page = null,
    int? PageSize = null);

public sealed record ResourcePageDto(IReadOnlyList<LearningResourceDto> Items, int Page, int PageSize, int TotalItems, int TotalPages);

/// <summary>Một ảnh, âm thanh hoặc video trong thư viện của di sản hay của một sự kiện trên dòng thời gian, để chọn làm nguồn học liệu.</summary>
public sealed record ResourceMediaSourceDto(
    long MediaId,
    LearningResourceType Type,
    string? Url,
    string? PreviewUrl,
    string? Caption,
    string? Credit,
    long? EventId,
    string? EventName,
    bool Embed);

/// <summary>Mô hình 3D đang xuất bản của di sản kèm ảnh xem trước và ghi công.</summary>
public sealed record ResourceModelSourceDto(
    long HeritageModelId,
    string? Title,
    string FileUrl,
    long FileSizeBytes,
    string? PosterUrl,
    string Credit,
    ModelFormat FileFormat,
    string? SceneConfigJson);

/// <summary>Các nguồn học liệu của một di sản đã xuất bản: ảnh, âm thanh, video (của di sản và các sự kiện) và mô hình 3D đang xuất bản (nếu có).</summary>
public sealed record ResourceSourcesDto(
    long HeritageId,
    string? HeritageName,
    IReadOnlyList<ResourceMediaSourceDto> Images,
    IReadOnlyList<ResourceMediaSourceDto> Audios,
    IReadOnlyList<ResourceMediaSourceDto> Videos,
    ResourceModelSourceDto? Model);

/// <summary>Kết quả xóa học liệu: số câu hỏi và phần bài học vẫn giữ học liệu (học sinh vẫn thấy) và câu thông báo.</summary>
public sealed record DeleteResourceResultDto(long Id, int QuestionCount, int SectionCount, string Message);
