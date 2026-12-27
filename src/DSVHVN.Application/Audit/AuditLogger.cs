using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;

namespace DSVHVN.Application.Audit;

/// <summary>
/// Dịch vụ ghi nhật ký thao tác dùng chung cho mọi chức năng. Bản ghi được thêm vào cùng DbContext với
/// thay đổi nghiệp vụ nên lưu cùng lần SaveChanges (cùng giao dịch). Bảng chỉ thêm: DbContext chặn sửa, xóa.
/// </summary>
public interface IAuditLogger
{
    /// <param name="actor">Người thực hiện; null nghĩa là hệ thống tự làm (<c>actor_role</c> = SYSTEM, không có IP).</param>
    /// <param name="oldValue">Giá trị trước, đổi sang JSON rút gọn. Không truyền mật khẩu, token, chữ ký.</param>
    /// <param name="newValue">Giá trị sau, đổi sang JSON rút gọn.</param>
    void Record(AuditAction action, string targetType, long? targetId, Actor? actor,
        object? oldValue = null, object? newValue = null);
}

public sealed class AuditLogger(IAppDbContext db) : IAuditLogger
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Giữ chữ tiếng Việt đọc được trong CSDL.
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void Record(AuditAction action, string targetType, long? targetId, Actor? actor,
        object? oldValue = null, object? newValue = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = actor?.UserId,
            ActorRole = actor?.AuditRole ?? ActorRole.SYSTEM,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            OldValue = ToJson(oldValue),
            NewValue = ToJson(newValue),
            IpAddress = actor?.IpAddress,
        });
    }

    private static string? ToJson(object? value) => value is null ? null : JsonSerializer.Serialize(value, Json);
}

/// <summary>Nhãn tiếng Việt của mã thao tác và vai trò cho màn hình Nhật ký thao tác; giao diện chỉ tiếng Việt.</summary>
public static class AuditLabels
{
    public static string Of(AuditAction action) => action switch
    {
        AuditAction.LOGIN => "Đăng nhập web quản trị",
        AuditAction.LOGIN_LOCKED_OUT => "Tạm khóa đăng nhập do sai 5 lần",
        AuditAction.ORG_CREATED => "Tạo trường",
        AuditAction.ORG_DEACTIVATED => "Ngừng trường",
        AuditAction.ACCOUNT_CREATED => "Tạo tài khoản",
        AuditAction.ACCOUNT_LOCKED => "Khóa tài khoản",
        AuditAction.ACCOUNT_UNLOCKED => "Mở khóa tài khoản",
        AuditAction.ACCOUNT_DELETED => "Xóa tài khoản giáo viên",
        AuditAction.HERITAGE_PUBLISHED => "Xuất bản di sản",
        AuditAction.HERITAGE_ARCHIVED => "Ẩn di sản",
        AuditAction.HERITAGE_PREVIEW_ISSUED => "Cấp liên kết xem trước bản nháp di sản",
        AuditAction.TRANSLATION_APPROVED => "Duyệt bản dịch hoặc tóm tắt di sản",
        AuditAction.TRANSLATION_REJECTED => "Từ chối bản dịch hoặc tóm tắt di sản",
        AuditAction.HERITAGE_MODEL_CHANGED => "Thêm, thay, gỡ, ẩn hoặc hiện mô hình 3D của di sản",
        AuditAction.HERITAGE_NARRATION_CHANGED => "Tải lên thuyết minh tạo sẵn của tóm tắt di sản",
        AuditAction.STUDENT_ACCOUNTS_CREATED =>"Thêm học sinh và tạo tài khoản",
        AuditAction.STUDENT_PASSWORD_RESET => "Đặt lại mật khẩu học sinh",
        AuditAction.STUDENT_DEACTIVATED => "Vô hiệu hoặc xóa học sinh",
        AuditAction.STUDENT_REACTIVATED => "Mở lại học sinh",
        AuditAction.QUIZ_PUBLISHED => "Phát hành bài kiểm tra",
        AuditAction.QUIZ_CLOSED => "Đóng bài kiểm tra",
        AuditAction.QUIZ_SESSION_UPDATED => "Đặt giờ bài kiểm tra cho lớp",
        AuditAction.QUIZ_SESSION_CLOSED => "Đóng bài kiểm tra của một lớp",
        AuditAction.STUDENT_TRANSFERRED => "Chuyển lớp học sinh",
        AuditAction.CLASS_PROMOTED => "Lên lớp",
        AuditAction.TEACHING_ASSIGNED => "Phân công giáo viên dạy môn",
        AuditAction.TEACHING_UNASSIGNED => "Bỏ phân công giáo viên dạy môn",
        AuditAction.QUESTION_HIDDEN => "Ẩn câu hỏi",
        AuditAction.QUESTION_RESTORED => "Hiện lại câu hỏi",
        AuditAction.PLAN_UPDATED => "Cập nhật gói dịch vụ",
        AuditAction.SUBSCRIPTION_CHANGED => "Đổi gói của trường",
        AuditAction.BILLING_STATUS_CHANGED => "Hệ thống đổi trạng thái gói, hóa đơn, giao dịch",
        AuditAction.IPN_REJECTED => "Từ chối IPN",
        AuditAction.AD_REWARD_REJECTED => "Từ chối phần thưởng quảng cáo",
        AuditAction.LESSON_SAMPLE_REQUESTED => "Đề xuất bài học vào thư viện bài mẫu",
        AuditAction.LESSON_SAMPLE_WITHDRAWN => "Rút bài học khỏi thư viện bài mẫu",
        AuditAction.LESSON_SAMPLE_APPROVED => "Duyệt bài mẫu vào thư viện",
        AuditAction.LESSON_SAMPLE_REJECTED => "Từ chối hoặc gỡ bài mẫu khỏi thư viện",
        AuditAction.LESSON_SAMPLE_USED => "Dùng bài mẫu cho lớp của mình",
        AuditAction.CURRICULUM_TOPIC_CREATED => "Thêm chủ đề chương trình",
        AuditAction.CURRICULUM_TOPIC_UPDATED => "Sửa chủ đề chương trình",
        AuditAction.CURRICULUM_TOPIC_DEACTIVATED => "Ngừng dùng chủ đề chương trình",
        AuditAction.CURRICULUM_TOPIC_ACTIVATED => "Dùng lại chủ đề chương trình",
        AuditAction.CURRICULUM_TOPIC_HERITAGES_CHANGED => "Đổi danh sách di sản của chủ đề chương trình",
        AuditAction.SUBJECT_CREATED => "Thêm môn học",
        AuditAction.SUBJECT_UPDATED => "Sửa môn học",
        AuditAction.SUBJECT_DEACTIVATED => "Ngừng dùng môn học",
        AuditAction.SUBJECT_ACTIVATED => "Dùng lại môn học",
        AuditAction.GRADE_SUBJECT_ADDED => "Gắn môn học cho khối",
        AuditAction.GRADE_SUBJECT_DEACTIVATED => "Bỏ môn học khỏi khối",
        AuditAction.GRADE_SUBJECT_ACTIVATED => "Gắn lại môn học cho khối",
        AuditAction.SCHOOL_YEAR_CREATED => "Thêm năm học",
        AuditAction.SCHOOL_YEAR_UPDATED => "Sửa năm học",
        AuditAction.SCHOOL_YEAR_CLOSED => "Đóng năm học",
        AuditAction.SCHOOL_YEAR_REOPENED => "Mở lại năm học",
        AuditAction.EVENT_VERIFIED => "Ghi kết quả thẩm định sự kiện",
        AuditAction.RECONSTRUCTION_CREATED => "Tạo hồ sơ dựng mô hình 3D",
        AuditAction.RECONSTRUCTION_UPDATED => "Sửa hồ sơ dựng mô hình 3D",
        AuditAction.RECONSTRUCTION_STATUS_CHANGED => "Chuyển giai đoạn hồ sơ dựng mô hình 3D",
        AuditAction.RECONSTRUCTION_DELETED => "Xóa hồ sơ dựng mô hình 3D",
        AuditAction.HERITAGE_REVIEW_SUBMITTED => "Nộp thẩm định di sản",
        AuditAction.HERITAGE_REVIEWED => "Ghi kết quả thẩm định di sản",
        AuditAction.HERITAGE_TEACHING_LEVELS_CHANGED => "Đổi cấp học được dùng di sản để dạy",
        _ => action.ToString(),
    };

    public static string Of(ActorRole role) => role switch
    {
        ActorRole.ADMIN => "Quản trị hệ thống",
        ActorRole.ORG_ADMIN => "Quản trị trường",
        ActorRole.TEACHER => "Giáo viên",
        ActorRole.STUDENT => "Học sinh",
        ActorRole.SYSTEM => "Hệ thống",
        _ => role.ToString(),
    };
}
