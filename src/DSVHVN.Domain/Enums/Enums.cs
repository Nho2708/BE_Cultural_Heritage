namespace DSVHVN.Domain.Enums;

// Tên thành viên viết HOA đúng như CSDL v3: tên thành viên chính là giá trị lưu trong CSDL (nvarchar(20) + CHECK,
// hoặc chuỗi không CHECK) và là giá trị trong JSON của API. Giao diện luôn hiện nhãn tiếng Việt tương ứng.
// Đổi tên hay thêm bớt thành viên của enum có CHECK là đổi dữ liệu: phải kèm migration mới.
// 18 kiểu enum của CSDL, cộng ba danh mục mã lưu dạng chuỗi không CHECK (vai trò, vai trò người thực hiện, mã thao tác).

/// <summary><c>users.status</c>: hoạt động, bị khóa, ngừng sử dụng.</summary>
public enum UserStatus
{
    ACTIVE,
    LOCKED,
    INACTIVE,
}

/// <summary><c>heritages.status</c>, <c>lessons.status</c>: đang soạn, đã xuất bản, lưu trữ.</summary>
public enum ContentStatus
{
    DRAFT,
    PUBLISHED,
    ARCHIVED,
}

/// <summary>
/// <c>lessons.sample_status</c>: trạng thái của bài trong thư viện bài mẫu dùng chung (cột được NULL: không ở thư viện).
/// PENDING chờ quản trị hệ thống duyệt, APPROVED trong thư viện, REJECTED bị từ chối hoặc bị gỡ.
/// </summary>
public enum LessonSampleStatus
{
    PENDING,
    APPROVED,
    REJECTED,
}

/// <summary><c>heritage_models.file_format</c>: tệp <c>.glb</c> (glTF 2.0 nhị phân một tệp) hoặc mô hình dựng trực tiếp bằng <c>THREEJS</c> (Template + JSON).</summary>
public enum ModelFormat
{
    GLB,
    THREEJS,
}

/// <summary><c>heritages.heritage_type</c>: vật thể, phi vật thể, thiên nhiên, hỗn hợp, tư liệu.</summary>
public enum HeritageType
{
    TANGIBLE,
    INTANGIBLE,
    NATURAL,
    MIXED,
    DOCUMENTARY,
}

/// <summary><c>heritages.recognition_level</c>: UNESCO, quốc gia đặc biệt, quốc gia, cấp tỉnh, chưa xếp hạng.</summary>
public enum RecognitionLevel
{
    UNESCO,
    NATIONAL_SPECIAL,
    NATIONAL,
    PROVINCIAL,
    NONE,
}

/// <summary>
/// <c>ai_generations.task_type</c>: soạn nội dung bài học theo cấp, tạo câu hỏi (tác vụ của giáo viên, gắn với bài học);
/// dịch di sản, tóm tắt di sản (tác vụ của quản trị hệ thống, gắn với di sản; CSDL v4).
/// </summary>
public enum AiTaskType
{
    LESSON_SUMMARY,
    QUIZ_GENERATION,
    HERITAGE_TRANSLATION,
    HERITAGE_SUMMARY,
    LESSON_SECTION_REWRITE,
    MODEL_3D_GENERATION,
}

/// <summary>
/// <c>lesson_sections.section_type</c> (CSDL v4): loại phần nội dung của bài học theo khung của cấp. Loại dùng được theo cấp của lớp
/// kiểm ở tầng code (<c>LessonFrames</c>): cấp 1 STORY, IMAGE; cấp 2 READING, IMAGE, MILESTONE;
/// cấp 3 READING, SOURCE_EXCERPT, MILESTONE, REFLECTION.
/// </summary>
public enum LessonSectionType
{
    STORY,
    IMAGE,
    READING,
    MILESTONE,
    SOURCE_EXCERPT,
    REFLECTION,
}

/// <summary><c>ai_generations.status</c>: đang xử lý, thành công, lỗi.</summary>
public enum AiTaskStatus
{
    PROCESSING,
    SUCCEEDED,
    FAILED,
}

/// <summary>
/// <c>questions.question_type</c> (CSDL v4): 8 dạng. Cấp dùng được của từng dạng nằm ở <c>QuestionTypes</c> (bảng cố định trong code).
/// Hai giá trị đầu có từ CSDL v3.
/// </summary>
public enum QuestionType
{
    SINGLE_CHOICE,
    TRUE_FALSE,
    IMAGE_CHOICE,
    MATCHING,
    ORDERING,
    FILL_BLANK,
    MULTI_TRUE_FALSE,
    SOURCE_READING,
}

/// <summary><c>questions.difficulty_level</c>, <c>quizzes.difficulty_level</c>.</summary>
public enum DifficultyLevel
{
    EASY,
    MEDIUM,
    HARD,
}

/// <summary><c>questions.source</c>: giáo viên tự tạo hoặc AI tạo.</summary>
public enum QuestionSource
{
    MANUAL,
    AI,
}

/// <summary><c>questions.review_status</c>: chờ duyệt, đã duyệt, bị loại.</summary>
public enum ReviewStatus
{
    PENDING,
    APPROVED,
    REJECTED,
}

/// <summary><c>student_notifications.kind</c>: thông báo về một bài học hay một bài kiểm tra.</summary>
public enum StudentNotificationKind
{
    LESSON,
    QUIZ,
}

/// <summary><c>quizzes.status</c>: đang soạn, đã phát hành (khóa sửa câu hỏi), đã đóng.</summary>
public enum QuizStatus
{
    DRAFT,
    PUBLISHED,
    CLOSED,
}

/// <summary><c>attempts.status</c>: đang làm, đã nộp, hết giờ hệ thống tự nộp.</summary>
public enum AttemptStatus
{
    IN_PROGRESS,
    SUBMITTED,
    EXPIRED,
}

/// <summary><c>enrollments.status</c>: đang học lớp này, đã chuyển sang lớp khác, đã học xong lớp (lên lớp).</summary>
public enum EnrollmentStatus
{
    ACTIVE,
    TRANSFERRED,
    COMPLETED,
}

/// <summary><c>quiz_sessions.status</c>: đợt kiểm tra của lớp đang dùng (giờ mở, giờ đóng quyết định nhận bài hay không), đã đóng (không nhận bài nữa).</summary>
public enum QuizSessionStatus
{
    ACTIVE,
    CLOSED,
}

/// <summary><c>school_years.status</c>: đang mở (nhận lớp mới), đã đóng (giữ lớp cũ, không nhận lớp mới).</summary>
public enum SchoolYearStatus
{
    ACTIVE,
    CLOSED,
}

/// <summary><c>subscriptions.status</c>, có PENDING cho đăng ký chờ thanh toán.</summary>
public enum SubscriptionStatus
{
    PENDING,
    ACTIVE,
    EXPIRED,
    CANCELLED,
}

/// <summary><c>invoices.status</c>: chưa thanh toán, đã thanh toán, đã hủy.</summary>
public enum InvoiceStatus
{
    UNPAID,
    PAID,
    CANCELLED,
}

/// <summary><c>payments.status</c>: chờ, thành công, thất bại, đã hoàn tiền.</summary>
public enum PaymentStatus
{
    PENDING,
    SUCCEEDED,
    FAILED,
    REFUNDED,
}

/// <summary><c>roles.code</c>: mã lưu dạng chuỗi, không có CHECK. Mỗi tài khoản đúng một trong bốn vai trò.</summary>
public enum RoleCode
{
    ADMIN,
    ORG_ADMIN,
    TEACHER,
    STUDENT,
}

/// <summary><c>audit_logs.actor_role</c>: bản sao <c>roles.code</c> lúc ghi, thêm SYSTEM khi hệ thống tự làm.</summary>
public enum ActorRole
{
    ADMIN,
    ORG_ADMIN,
    TEACHER,
    STUDENT,
    SYSTEM,
}

/// <summary>
/// <c>language_code</c> (CSDL v4): năm ngôn ngữ của phần công khai. Tên thành viên chính là mã lưu trong CSDL (chữ thường, khác các enum còn lại):
/// <c>vi</c> là bản gốc của mọi bản dịch, <c>en</c> do AI dịch rồi quản trị hệ thống duyệt, <c>ko</c>, <c>zh</c> (tiếng Trung giản thể, giao diện gọi là zh-Hans),
/// <c>ja</c> do AI dịch tự động và luôn mang nhãn "bản dịch máy".
/// </summary>
public enum LanguageCode
{
    vi,
    en,
    ko,
    zh,
    ja,
}

/// <summary>
/// <c>translation_status</c> (CSDL v4): trạng thái bản dịch và bản tóm tắt di sản. Tiếng Anh (bản dịch) và tiếng Việt, tiếng Anh (tóm tắt) đi qua
/// PENDING, APPROVED, REJECTED; tiếng Hàn, Trung, Nhật luôn là MACHINE (CHECK trong CSDL).
/// </summary>
public enum TranslationStatus
{
    MACHINE,
    PENDING,
    APPROVED,
    REJECTED,
}

/// <summary>
/// <c>audit_logs.action</c>: 27 mã thao tác được ghi nhật ký (21 mã của CSDL v3, <c>HERITAGE_PREVIEW_ISSUED</c> khi cấp liên kết xem trước bản nháp di sản,
/// <c>TRANSLATION_APPROVED</c>, <c>TRANSLATION_REJECTED</c> khi duyệt, từ chối bản dịch và tóm tắt di sản, <c>HERITAGE_MODEL_CHANGED</c> khi đổi mô hình 3D
/// <c>QUESTION_RESTORED</c> khi quản trị hệ thống hiện lại câu đã ẩn và <c>AD_REWARD_REJECTED</c> khi phần thưởng quảng cáo bị từ chối). Cột không có CHECK, danh sách hợp lệ kiểm ở tầng code.
/// Nền tảng tài khoản và tổ chức ghi 8 mã đầu; các mã còn lại do chức năng tương ứng ghi qua cùng <c>IAuditLogger</c>.
/// </summary>
public enum AuditAction
{
    LOGIN,
    LOGIN_LOCKED_OUT,
    ORG_CREATED,
    ORG_DEACTIVATED,
    ACCOUNT_CREATED,
    ACCOUNT_LOCKED,
    ACCOUNT_UNLOCKED,
    ACCOUNT_DELETED,
    HERITAGE_PUBLISHED,
    HERITAGE_ARCHIVED,
    HERITAGE_PREVIEW_ISSUED,
    TRANSLATION_APPROVED,
    TRANSLATION_REJECTED,
    STUDENT_ACCOUNTS_CREATED,
    STUDENT_PASSWORD_RESET,
    STUDENT_DEACTIVATED,
    STUDENT_REACTIVATED,
    QUIZ_PUBLISHED,
    QUIZ_CLOSED,
    QUESTION_HIDDEN,
    QUESTION_RESTORED,
    PLAN_UPDATED,
    SUBSCRIPTION_CHANGED,
    BILLING_STATUS_CHANGED,
    IPN_REJECTED,
    HERITAGE_MODEL_CHANGED,
    AD_REWARD_REJECTED,
    HERITAGE_NARRATION_CHANGED,
    LESSON_SAMPLE_REQUESTED,
    LESSON_SAMPLE_WITHDRAWN,
    LESSON_SAMPLE_APPROVED,
    LESSON_SAMPLE_REJECTED,
    LESSON_SAMPLE_USED,
    CURRICULUM_TOPIC_CREATED,
    CURRICULUM_TOPIC_UPDATED,
    CURRICULUM_TOPIC_DEACTIVATED,
    CURRICULUM_TOPIC_ACTIVATED,
    CURRICULUM_TOPIC_HERITAGES_CHANGED,
    SUBJECT_CREATED,
    SUBJECT_UPDATED,
    SUBJECT_DEACTIVATED,
    SUBJECT_ACTIVATED,
    GRADE_SUBJECT_ADDED,
    GRADE_SUBJECT_DEACTIVATED,
    GRADE_SUBJECT_ACTIVATED,
    SCHOOL_YEAR_CREATED,
    SCHOOL_YEAR_UPDATED,
    SCHOOL_YEAR_CLOSED,
    SCHOOL_YEAR_REOPENED,
    STUDENT_TRANSFERRED,
    CLASS_PROMOTED,
    TEACHING_ASSIGNED,
    TEACHING_UNASSIGNED,
    QUIZ_SESSION_UPDATED,
    QUIZ_SESSION_CLOSED,
    EVENT_VERIFIED,
    RECONSTRUCTION_CREATED,
    RECONSTRUCTION_UPDATED,
    RECONSTRUCTION_STATUS_CHANGED,
    RECONSTRUCTION_DELETED,
    HERITAGE_REVIEW_SUBMITTED,
    HERITAGE_REVIEWED,
    HERITAGE_TEACHING_LEVELS_CHANGED,
}

/// <summary>Cách gom nhóm của biểu đồ tổng quan theo thời gian: theo ngày hoặc theo tháng (giờ Việt Nam).</summary>
public enum TrendGranularity
{
    DAY,
    MONTH,
}

/// <summary><c>client_platform</c> (CSDL v4): nền tảng của thiết bị khách. Web và app dùng chung một API.</summary>
public enum ClientPlatform
{
    ANDROID,
    IOS,
    WEB,
}

/// <summary>
/// <c>guest_activities.activity_type</c> (CSDL v4): tìm kiếm (lưu từ khóa), xem chi tiết, đọc tóm tắt, nghe thuyết minh, xem mô hình 3D.
/// Tìm kiếm cần từ khóa; các loại còn lại cần di sản (CHECK trong CSDL).
/// </summary>
public enum GuestActivityType
{
    SEARCH,
    VIEW,
    READ_SUMMARY,
    LISTEN,
    VIEW_3D,
}

/// <summary>
/// <c>ad_network</c> (CSDL v4): hai mạng quảng cáo có thưởng của Google. <c>ADMOB</c> trong app (phần thưởng được Google xác minh phía máy chủ bằng chữ ký);
/// <c>AD_MANAGER</c> trên web (trình duyệt báo phần thưởng, kém tin cậy hơn nên có giới hạn tần suất). Không có chiến dịch quảng cáo tự quản lý.
/// </summary>
public enum AdNetwork
{
    ADMOB,
    AD_MANAGER,
}

/// <summary><c>heritage_narrations.part</c>: thuyết minh đọc bản tóm tắt ngắn hay toàn bộ nội dung di sản.</summary>
public enum NarrationPart
{
    SUMMARY,
    CONTENT,
}

/// <summary>
/// <c>learning_resources.resource_type</c>: học liệu gắn vào câu hỏi và phần bài học. Ảnh, âm thanh, video lấy từ thư viện của di sản (bảng <c>media</c>)
/// hoặc tệp giáo viên tải lên; mô hình 3D chỉ lấy từ mô hình 3D đã xuất bản của di sản (CHECK trong CSDL).
/// </summary>
public enum LearningResourceType
{
    IMAGE,
    AUDIO,
    VIDEO,
    MODEL_3D,
}

/// <summary>
/// <c>heritages.review_status</c>: hồ sơ thẩm định nội dung của di sản (cột được NULL: chưa nộp lần nào). SUBMITTED chờ thẩm định, NEEDS_REVISION trả về để sửa,
/// REJECTED từ chối, VERIFIED đủ hai lượt thẩm định, OUTDATED nội dung đã đổi sau khi nộp hoặc sau khi đạt nên phải nộp lại.
/// </summary>
public enum HeritageReviewStatus
{
    SUBMITTED,
    NEEDS_REVISION,
    REJECTED,
    VERIFIED,
    OUTDATED,
}

/// <summary><c>heritage_reviews.kind</c>: EXPERT thẩm định chuyên môn (sự kiện, niên đại, tên riêng), COPYRIGHT thẩm định bản quyền ảnh và tư liệu.</summary>
public enum HeritageReviewKind
{
    EXPERT,
    COPYRIGHT,
}

/// <summary><c>heritage_reviews.decision</c>.</summary>
public enum HeritageReviewDecision
{
    APPROVED,
    NEEDS_REVISION,
    REJECTED,
}

/// <summary><c>event_verifications.result</c>: kết quả một lần người thẩm định đối chiếu sự kiện với nguồn. Lần thẩm định mới nhất là trạng thái của sự kiện.</summary>
public enum VerificationResult
{
    CONFIRMED,
    REJECTED,
    NEEDS_MORE_SOURCES,
}

/// <summary>
/// <c>reconstructions.method</c>: cách dựng mô hình 3D. Chụp ảnh quanh công trình còn tồn tại rồi ghép ảnh thành khối; dựng tay từ bản đồ, bản vẽ, mô tả;
/// hoặc dựng từ khuôn mẫu kiến trúc có sẵn của web học tập cùng tham số theo tư liệu (không cần tệp .glb).
/// </summary>
public enum ReconstructionMethod
{
    FROM_PHOTOS,
    FROM_DRAWINGS,
    FROM_TEMPLATE,
}

/// <summary><c>reconstructions.status</c>: thu thập tư liệu, đang dựng, chờ duyệt, đã xuất bản, đã hủy.</summary>
public enum ReconstructionStatus
{
    COLLECTING,
    MODELING,
    REVIEWING,
    PUBLISHED,
    CANCELLED,
}

/// <summary><c>reconstruction_materials.material_type</c>: bản đồ, bản vẽ, ảnh, văn bản mô tả.</summary>
public enum MaterialType
{
    MAP,
    DRAWING,
    PHOTO,
    TEXT,
}

/// <summary><c>reconstruction_steps.status</c>: chưa làm, đang làm, đã xong.</summary>
public enum StepStatus
{
    TODO,
    DOING,
    DONE,
}
