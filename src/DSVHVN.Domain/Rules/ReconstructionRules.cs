using DSVHVN.Domain.Enums;

namespace DSVHVN.Domain.Rules;

/// <summary>Quy tắc thuần của thẩm định sự kiện và hồ sơ dựng mô hình 3D: độ dài, các bước tạo sẵn theo cách dựng, nhãn tiếng Việt.</summary>
public static class ReconstructionRules
{
    public const int ReviewerNameMaxLength = 255;
    public const int NoteMaxLength = 2000;
    public const int TitleMaxLength = 255;
    public const int TargetPeriodMaxLength = 255;
    public const int UrlMaxLength = 500;
    public const int SourceNameMaxLength = 255;
    public const int LicenseNameMaxLength = 100;
    public const int StepNameMaxLength = 255;

    /// <summary>Số nguồn đối chiếu tối đa của một lần thẩm định.</summary>
    public const int MaxReferencesPerVerification = 20;

    /// <summary>Số bước tối đa của một hồ sơ.</summary>
    public const int MaxSteps = 30;

    /// <summary>Tệp tư liệu PDF tối đa 10 MB (ảnh theo quy tắc ảnh chung, tối đa 5 MB).</summary>
    public const int MaxPdfBytes = 10 * 1024 * 1024;

    /// <summary>Các bước tạo sẵn khi lập hồ sơ, theo cách dựng.</summary>
    public static IReadOnlyList<string> DefaultSteps(ReconstructionMethod method) => method switch
    {
        ReconstructionMethod.FROM_PHOTOS =>
        [
            "Chụp ảnh quanh công trình",
            "Ghép ảnh thành khối",
            "Làm sạch, giảm số mặt",
            "Gắn vật liệu",
            "Xuất tệp .glb",
        ],
        ReconstructionMethod.FROM_DRAWINGS =>
        [
            "Chốt tỉ lệ từ bản đồ, bản vẽ",
            "Dựng nền và khối chính",
            "Dựng chi tiết",
            "Gắn vật liệu",
            "Đánh dấu phần phỏng dựng",
            "Xuất tệp .glb",
        ],
        _ =>
        [
            "Chọn khuôn mẫu",
            "Đặt tham số theo tư liệu",
            "Kiểm hình so với tư liệu",
        ],
    };

    /// <summary>Định dạng mô hình kết quả theo cách dựng: khuôn mẫu cho ra mô hình Three.js, hai cách còn lại cho ra tệp <c>.glb</c>.</summary>
    public static ModelFormat ResultFormat(ReconstructionMethod method) =>
        method == ReconstructionMethod.FROM_TEMPLATE ? ModelFormat.THREEJS : ModelFormat.GLB;

    /// <summary>Hồ sơ còn sửa được phần căn cứ (tư liệu, bước, kết quả): đang thu thập hoặc đang dựng.</summary>
    public static bool IsOpen(ReconstructionStatus status) => status is ReconstructionStatus.COLLECTING or ReconstructionStatus.MODELING;

    public static string Label(VerificationResult result) => result switch
    {
        VerificationResult.CONFIRMED => "Đã xác nhận",
        VerificationResult.REJECTED => "Không xác nhận",
        _ => "Cần thêm nguồn",
    };

    public static string Label(ReconstructionMethod method) => method switch
    {
        ReconstructionMethod.FROM_PHOTOS => "Chụp ảnh quanh công trình",
        ReconstructionMethod.FROM_DRAWINGS => "Dựng tay từ bản đồ, bản vẽ, mô tả",
        _ => "Dựng từ khuôn mẫu kiến trúc",
    };

    public static string Label(ReconstructionStatus status) => status switch
    {
        ReconstructionStatus.COLLECTING => "Thu thập tư liệu",
        ReconstructionStatus.MODELING => "Đang dựng",
        ReconstructionStatus.REVIEWING => "Chờ duyệt",
        ReconstructionStatus.PUBLISHED => "Đã xuất bản",
        _ => "Đã hủy",
    };

    public static string Label(MaterialType type) => type switch
    {
        MaterialType.MAP => "Bản đồ",
        MaterialType.DRAWING => "Bản vẽ",
        MaterialType.PHOTO => "Ảnh",
        _ => "Văn bản",
    };

    public static string Label(StepStatus status) => status switch
    {
        StepStatus.TODO => "Chưa làm",
        StepStatus.DOING => "Đang làm",
        _ => "Đã xong",
    };

    /// <summary>Tệp PDF nhận ra bằng chữ ký đầu tệp <c>%PDF-</c>.</summary>
    public static bool IsPdf(ReadOnlySpan<byte> content) => content.Length >= 5 && content[..5].SequenceEqual("%PDF-"u8);
}
