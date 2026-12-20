using DSVHVN.Domain.Classes;

namespace DSVHVN.Domain.Rules;

/// <summary>Quy tắc thuần của chủ đề chương trình môn học: độ dài các trường theo cột, khối 6-12 và số di sản tối đa của một chủ đề. Không chạm CSDL.</summary>
public static class CurriculumRules
{
    public const int SubjectMaxLength = 100;
    public const int GroupTitleMaxLength = 255;
    public const int TitleMaxLength = 255;
    public const int DescriptionMaxLength = 1000;
    public const int SourceUrlMaxLength = 500;

    /// <summary>Số di sản tối đa gắn với một chủ đề.</summary>
    public const int MaxHeritagesPerTopic = 200;

    /// <summary>Thứ tự trong chương trình: số nguyên từ 0 đến 1.000.000.</summary>
    public const int MaxSortOrder = 1_000_000;

    /// <summary>Chủ đề chương trình chỉ có ở cấp 2 và cấp 3 (khối 6-12); hệ thống không còn chủ đề của tiểu học.</summary>
    public const int MinTopicGrade = 6;

    public const int MaxTopicGrade = SchoolClass.MaxGrade;

    /// <summary>Khối hợp lệ để lọc (khối của lớp, 1-12): lọc theo khối không có chủ đề thì danh sách trống.</summary>
    public static bool IsValidGrade(int grade) => grade is >= SchoolClass.MinGrade and <= SchoolClass.MaxGrade;

    /// <summary>Khối hợp lệ của một chủ đề khi thêm hoặc sửa: 6-12.</summary>
    public static bool IsValidTopicGrade(int grade) => grade is >= MinTopicGrade and <= MaxTopicGrade;
}

/// <summary>
/// Danh mục khối và môn học: tên khối, độ dài tên môn, thứ tự, và môn mặc định của từng khối theo chương trình phổ thông
/// (khối 1-3 Tự nhiên và Xã hội, khối 4-9 Lịch sử và Địa lí, khối 10-12 Lịch sử). Môn mặc định dùng khi chuyển dữ liệu cũ
/// chưa có môn (bài học, phân công giảng dạy) và là môn nạp sẵn của mỗi khối. Không chạm CSDL.
/// </summary>
public static class GradeSubjectRules
{
    public const string NatureAndSociety = "Tự nhiên và Xã hội";
    public const string HistoryAndGeography = "Lịch sử và Địa lí";
    public const string History = "Lịch sử";

    public const int SubjectNameMaxLength = 100;

    /// <summary>Thứ tự hiển thị của môn: số nguyên từ 0 đến 1.000.000.</summary>
    public const int MaxSortOrder = 1_000_000;

    /// <summary>Khối hợp lệ 1-12.</summary>
    public static bool IsValidGrade(int grade) => grade is >= SchoolClass.MinGrade and <= SchoolClass.MaxGrade;

    public static string GradeName(int grade) => $"Khối {grade}";

    /// <summary>Môn mặc định của khối.</summary>
    public static string DefaultSubjectOf(int grade) => grade switch
    {
        <= 3 => NatureAndSociety,
        <= 9 => HistoryAndGeography,
        _ => History,
    };
}
