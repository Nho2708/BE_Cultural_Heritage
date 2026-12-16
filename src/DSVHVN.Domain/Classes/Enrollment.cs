using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Identity;

namespace DSVHVN.Domain.Classes;

/// <summary>
/// Bảng <c>enrollments</c>: học sinh học ở một lớp trong một khoảng thời gian. (học sinh, lớp) không trùng; mỗi học sinh tối đa một ghi danh
/// đang học (<see cref="EnrollmentStatus.ACTIVE"/>, chỉ mục không trùng có lọc) và đó là lớp hiện tại của em. Chuyển lớp kết thúc ghi danh cũ
/// ở trạng thái đã chuyển lớp; lên lớp kết thúc ghi danh cũ ở trạng thái đã học xong lớp. Lớp cũ vẫn giữ các em đã học xong để xem lại kết quả.
/// </summary>
public class Enrollment
{
    public long Id { get; set; }

    public long StudentId { get; set; }
    public Student? Student { get; set; }

    public long ClassId { get; set; }
    public SchoolClass? Class { get; set; }

    /// <summary>Lúc em vào lớp (UTC).</summary>
    public DateTime EnrolledAt { get; set; }

    /// <summary>Lúc em rời lớp (UTC); NULL khi em còn đang học lớp này.</summary>
    public DateTime? LeftAt { get; set; }

    public EnrollmentStatus Status { get; set; } = EnrollmentStatus.ACTIVE;
}

/// <summary>
/// Bảng <c>teaching_assignments</c>: giáo viên bộ môn được phân công dạy một môn của khối cho một lớp. (lớp, môn của khối) không trùng:
/// mỗi môn của lớp một giáo viên. Giáo viên được phân công thấy lớp, giao được bài của môn đó cho lớp và xem kết quả của lớp.
/// </summary>
public class TeachingAssignment
{
    public long Id { get; set; }

    public long TeacherId { get; set; }
    public User? Teacher { get; set; }

    public long ClassId { get; set; }
    public SchoolClass? Class { get; set; }

    public int GradeSubjectId { get; set; }
    public GradeSubject? GradeSubject { get; set; }

    public DateTime AssignedAt { get; set; }
}
