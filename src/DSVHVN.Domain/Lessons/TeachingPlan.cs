using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Common;
using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Identity;

namespace DSVHVN.Domain.Lessons;

/// <summary>
/// Bảng <c>teaching_plans</c>: kế hoạch dạy học của MỘT môn của một khối trong MỘT năm học của trường, gồm các bài học theo thứ tự.
/// (năm học, môn của khối) không trùng: giáo viên cùng dạy môn đó trong năm học dùng chung một kế hoạch. Kế hoạch tự sinh khi giáo viên
/// giao bài đầu tiên của môn đó cho một lớp của năm học.
/// </summary>
public class TeachingPlan : IHasCreatedAt, IHasUpdatedAt
{
    public long Id { get; set; }

    public long SchoolYearId { get; set; }
    public SchoolYear? SchoolYear { get; set; }

    public int GradeSubjectId { get; set; }
    public GradeSubject? GradeSubject { get; set; }

    /// <summary>Giáo viên đã làm kế hoạch sinh ra (người giao bài đầu tiên).</summary>
    public long CreatedBy { get; set; }
    public User? Creator { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<PlannedLesson> Lessons { get; set; } = [];
}

/// <summary>
/// Bảng <c>planned_lessons</c>: một bài học trong kế hoạch dạy học, ở vị trí <see cref="SortOrder"/>. (kế hoạch, bài học) không trùng.
/// <see cref="RequiresPrevious"/> bật thì học sinh phải học xong bài liền trước (cùng kế hoạch, đã giao cho lớp em) mới mở được bài này.
/// </summary>
public class PlannedLesson
{
    public long Id { get; set; }

    public long TeachingPlanId { get; set; }
    public TeachingPlan? TeachingPlan { get; set; }

    public long LessonId { get; set; }
    public Lesson? Lesson { get; set; }

    /// <summary>Thứ tự học trong kế hoạch, nhỏ học trước.</summary>
    public int SortOrder { get; set; }

    /// <summary>Phải học xong bài liền trước mới mở. bit NOT NULL DEFAULT 0.</summary>
    public bool RequiresPrevious { get; set; }

    /// <summary>Các lớp đã được giao bài này trong kế hoạch.</summary>
    public List<AssignedLesson> Assignments { get; set; } = [];
}

/// <summary>
/// Bảng <c>assigned_lessons</c>: bài học trong kế hoạch đã giao cho MỘT lớp. (bài trong kế hoạch, lớp) không trùng. Mỗi lớp một mã bài học riêng
/// (<see cref="AccessCode"/>, không trùng khi có giá trị): học sinh của lớp nhập mã để mở bài và các bài kiểm tra của bài. Lớp phải cùng trường, cùng khối
/// với môn của khối của bài, cùng năm học với kế hoạch, và giáo viên giao phải dạy lớp đó.
/// </summary>
public class AssignedLesson
{
    public long Id { get; set; }

    public long PlannedLessonId { get; set; }
    public PlannedLesson? PlannedLesson { get; set; }

    public long ClassId { get; set; }
    public SchoolClass? Class { get; set; }

    /// <summary>
    /// Mã bài học của lớp (BH + 6 ký tự). NULL chỉ khi bài còn là bản nháp (dòng chuyển từ dữ liệu cũ): lần xuất bản sau sinh mã cho mọi lớp đã giao chưa có mã.
    /// </summary>
    public string? AccessCode { get; set; }

    /// <summary>Giờ mở bài cho lớp (UTC); NULL là mở ngay.</summary>
    public DateTime? OpenAt { get; set; }

    /// <summary>Hạn học xong (UTC), chỉ để nhắc; NULL là không hạn.</summary>
    public DateTime? DueAt { get; set; }

    /// <summary>Giáo viên đã giao.</summary>
    public long AssignedBy { get; set; }
    public User? Assigner { get; set; }

    public DateTime AssignedAt { get; set; }

    /// <summary>Lần gần nhất thầy cô gửi thông báo bài học này cho lớp (UTC); NULL là chưa gửi.</summary>
    public DateTime? NotifiedAt { get; set; }
}
