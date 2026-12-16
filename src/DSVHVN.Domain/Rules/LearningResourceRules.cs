using System.Text;
using System.Text.RegularExpressions;
using DSVHVN.Domain.Enums;

namespace DSVHVN.Domain.Rules;

/// <summary>
/// Quy tắc thuần của học liệu gắn vào câu hỏi và phần bài học: số học liệu tối đa, độ dài các trường, đoạn phát, góc nhìn 3D,
/// và nhận dạng tệp âm thanh, video tải lên bằng chữ ký ở đầu tệp (không tin đuôi tệp hay loại nội dung khai báo).
/// </summary>
public static partial class LearningResourceRules
{
    /// <summary>Một câu hỏi có tối đa 3 học liệu.</summary>
    public const int MaxPerQuestion = 3;

    /// <summary>Một phần bài học có tối đa 3 học liệu.</summary>
    public const int MaxPerSection = 3;

    public const int TitleMaxLength = 255;
    public const int AltTextMaxLength = 500;
    public const int CreditMaxLength = 500;
    public const int UrlMaxLength = 500;
    public const int CameraOrbitMaxLength = 64;

    /// <summary>Giây lớn nhất của đoạn phát (6 giờ), đủ cho mọi bản ghi âm, video.</summary>
    public const int MaxClipSecond = 6 * 60 * 60;

    /// <summary>Tên hiển thị tiếng Việt của loại học liệu.</summary>
    public static string NameOf(LearningResourceType type) => type switch
    {
        LearningResourceType.IMAGE => "Ảnh",
        LearningResourceType.AUDIO => "Âm thanh",
        LearningResourceType.VIDEO => "Video",
        _ => "Mô hình 3D",
    };

    /// <summary>Ảnh và mô hình 3D bắt buộc chữ thay thế.</summary>
    public static bool RequiresAltText(LearningResourceType type) =>
        type is LearningResourceType.IMAGE or LearningResourceType.MODEL_3D;

    /// <summary>Âm thanh và video chọn được đoạn phát.</summary>
    public static bool HasClip(LearningResourceType type) =>
        type is LearningResourceType.AUDIO or LearningResourceType.VIDEO;

    /// <summary>Loại học liệu tương ứng với loại của dòng <c>media</c> (IMAGE, VIDEO, AUDIO); null nếu loại lạ.</summary>
    public static LearningResourceType? FromMediaType(string? mediaType) => mediaType?.Trim() switch
    {
        HeritageRules.MediaImage => LearningResourceType.IMAGE,
        HeritageRules.MediaAudio => LearningResourceType.AUDIO,
        HeritageRules.MediaVideo => LearningResourceType.VIDEO,
        _ => null,
    };

    /// <summary>
    /// Đoạn phát hợp lệ: cả hai để trống (phát cả tệp), hoặc chỉ có giây bắt đầu, hoặc chỉ có giây kết thúc, hoặc cả hai với bắt đầu nhỏ hơn kết thúc;
    /// các giây từ 0 tới <see cref="MaxClipSecond"/>. Trả câu lỗi (không có dấu chấm cuối) hoặc null nếu hợp lệ.
    /// </summary>
    public static string? ClipProblem(int? start, int? end)
    {
        if (start is < 0 or > MaxClipSecond) return $"giây bắt đầu từ 0 đến {MaxClipSecond}";
        if (end is < 1 or > MaxClipSecond) return $"giây kết thúc từ 1 đến {MaxClipSecond}";
        if (start is { } s && end is { } e && s >= e) return "giây bắt đầu phải nhỏ hơn giây kết thúc";
        return null;
    }

    /// <summary>
    /// Góc nhìn theo cú pháp <c>camera-orbit</c> của trình xem 3D web và app đang dùng: ba phần cách nhau bằng khoảng trắng — góc quay ngang, góc nghiêng
    /// (số kèm <c>deg</c> hoặc <c>rad</c>) và khoảng cách (số kèm <c>m</c>, <c>cm</c>, <c>mm</c> hoặc <c>%</c>); phần nào để máy tự chọn thì ghi <c>auto</c>.
    /// Ví dụ <c>45deg 75deg 105%</c>.
    /// </summary>
    public static bool IsValidCameraOrbit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = NormalizeCameraOrbit(value);
        return text.Length <= CameraOrbitMaxLength && CameraOrbit().IsMatch(text);
    }

    /// <summary>Gọn khoảng trắng của góc nhìn (một dấu cách giữa các phần).</summary>
    public static string NormalizeCameraOrbit(string value) => Whitespace().Replace(value.Trim(), " ");

    /// <summary>
    /// Đường dẫn là trang nhúng (vd trang video YouTube) chứ không phải tệp phát trực tiếp: âm thanh, video của thư viện di sản có thể là đường dẫn nhúng.
    /// Tệp trong kho của nền tảng và đường dẫn có đuôi tệp âm thanh, video thì phát trực tiếp.
    /// </summary>
    public static bool IsEmbedPage(LearningResourceType type, string? url)
    {
        if (type is not (LearningResourceType.AUDIO or LearningResourceType.VIDEO) || string.IsNullOrWhiteSpace(url)) return false;
        var path = url.Trim();
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0) path = path[..cut];
        return !MediaFileExtension().IsMatch(path);
    }

    // ---- Nhận dạng tệp âm thanh, video tải lên ----

    /// <summary>Định dạng tệp âm thanh, video nhận ra từ chữ ký ở đầu tệp.</summary>
    public enum MediaFileFormat
    {
        Unknown,
        Mp3,
        M4a,
        Ogg,
        Mp4,
        WebM,
    }

    /// <summary>
    /// Nhận dạng tệp âm thanh, video bằng nội dung: MP3 (thẻ ID3 hoặc khung MPEG), OGG (<c>OggS</c>), WebM (phần đầu EBML có kiểu tài liệu <c>webm</c>),
    /// và họ tệp ISO (hộp <c>ftyp</c>) — nhãn M4A/M4B/M4P là âm thanh M4A, nhãn khác là video MP4. Tệp M4A gắn nhãn chung (<c>mp42</c>, <c>isom</c>)
    /// thì người gọi đọc theo loại học liệu được chọn.
    /// </summary>
    public static MediaFileFormat Detect(ReadOnlySpan<byte> content)
    {
        if (content.Length < 12) return MediaFileFormat.Unknown;
        if (content[..3].SequenceEqual("ID3"u8)) return MediaFileFormat.Mp3;
        if (content[0] == 0xFF && (content[1] & 0xE0) == 0xE0 && (content[1] & 0x06) != 0) return MediaFileFormat.Mp3;
        if (content[..4].SequenceEqual("OggS"u8)) return MediaFileFormat.Ogg;
        if (content[0] == 0x1A && content[1] == 0x45 && content[2] == 0xDF && content[3] == 0xA3)
        {
            var head = Encoding.ASCII.GetString(content[..Math.Min(content.Length, 64)]);
            return head.Contains("webm", StringComparison.Ordinal) ? MediaFileFormat.WebM : MediaFileFormat.Unknown;
        }
        if (content[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(content[8..12]);
            return brand is "M4A " or "M4B " or "M4P " ? MediaFileFormat.M4a : MediaFileFormat.Mp4;
        }
        return MediaFileFormat.Unknown;
    }

    /// <summary>Họ tệp ISO (hộp <c>ftyp</c>): một tệp có thể là âm thanh M4A hoặc video MP4 tùy nội dung.</summary>
    public static bool IsIsoContainer(MediaFileFormat format) => format is MediaFileFormat.M4a or MediaFileFormat.Mp4;

    /// <summary>Đuôi lưu của định dạng (mp3, m4a, ogg, mp4, webm).</summary>
    public static string ExtensionOf(MediaFileFormat format) => format switch
    {
        MediaFileFormat.Mp3 => StoredFileRules.Mp3,
        MediaFileFormat.M4a => StoredFileRules.M4a,
        MediaFileFormat.Ogg => StoredFileRules.Ogg,
        MediaFileFormat.Mp4 => StoredFileRules.Mp4,
        MediaFileFormat.WebM => StoredFileRules.WebM,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>Loại nội dung (MIME) của đuôi tệp âm thanh, video.</summary>
    public static string ContentTypeOf(string extension) => extension switch
    {
        StoredFileRules.Mp3 => "audio/mpeg",
        StoredFileRules.M4a => "audio/mp4",
        StoredFileRules.Ogg => "audio/ogg",
        StoredFileRules.Mp4 => "video/mp4",
        StoredFileRules.WebM => "video/webm",
        _ => "application/octet-stream",
    };

    [GeneratedRegex(@"^(auto|-?\d+(\.\d+)?(deg|rad)) (auto|-?\d+(\.\d+)?(deg|rad)) (auto|\d+(\.\d+)?(m|cm|mm|%))$")]
    private static partial Regex CameraOrbit();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\.(mp3|m4a|ogg|oga|wav|aac|mp4|webm|m4v|mov)$", RegexOptions.IgnoreCase)]
    private static partial Regex MediaFileExtension();
}
