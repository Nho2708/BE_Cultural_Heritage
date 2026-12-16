using DSVHVN.Application.Common;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Classes;

/// <summary>
/// Phạm vi lớp của giáo viên. Lớp phải thuộc trường của người gọi và chưa xóa mềm; giáo viên thấy lớp khi là giáo viên chủ nhiệm
/// (<c>classes.teacher_id</c>) hoặc được phân công dạy một môn của lớp (<c>teaching_assignments</c>). Sửa, xóa lớp và thay đổi danh sách học sinh
/// chỉ giáo viên chủ nhiệm làm được. Lớp không thuộc phạm vi (kể cả lớp cùng trường) trả 404 như không tồn tại.
/// </summary>
public static class ClassScope
{
    /// <summary>Các lớp giáo viên thấy và dạy: chủ nhiệm hoặc được phân công ít nhất một môn.</summary>
    public static IQueryable<SchoolClass> ClassesOf(this IAppDbContext db, Actor actor)
    {
        var orgId = RequireTeacher(actor);
        return db.Classes.Where(c => c.OrganizationId == orgId && c.DeletedAt == null
                                     && (c.TeacherId == actor.UserId || c.TeachingAssignments.Any(t => t.TeacherId == actor.UserId)));
    }

    /// <summary>Các lớp giáo viên chủ nhiệm: sửa, xóa lớp, thêm, sửa, chuyển học sinh, lên lớp.</summary>
    public static IQueryable<SchoolClass> HomeroomClassesOf(this IAppDbContext db, Actor actor)
    {
        var orgId = RequireTeacher(actor);
        return db.Classes.Where(c => c.OrganizationId == orgId && c.DeletedAt == null && c.TeacherId == actor.UserId);
    }

    /// <summary>
    /// Các lớp mà giáo viên đang dạy, dùng ở mọi chỗ hỏi "giáo viên có dạy lớp này không" mà không gắn với một môn (xem và sửa kế hoạch dạy học,
    /// gửi thông báo, xem bài đã giao): chủ nhiệm hoặc được phân công.
    /// </summary>
    public static IQueryable<SchoolClass> ClassesTaughtBy(this IAppDbContext db, Actor actor) => db.ClassesOf(actor);

    /// <summary>
    /// Các lớp mà giáo viên được giao bài của môn của khối <paramref name="gradeSubjectId"/>: giáo viên được phân công đúng môn đó cho lớp,
    /// hoặc giáo viên chủ nhiệm của lớp (giao được mọi môn của khối).
    /// </summary>
    public static IQueryable<SchoolClass> ClassesTaughtFor(this IAppDbContext db, Actor actor, int gradeSubjectId)
    {
        var orgId = RequireTeacher(actor);
        return db.Classes.Where(c => c.OrganizationId == orgId && c.DeletedAt == null
                                     && (c.TeacherId == actor.UserId
                                         || c.TeachingAssignments.Any(t => t.TeacherId == actor.UserId && t.GradeSubjectId == gradeSubjectId)));
    }

    public static async Task<SchoolClass> FindClassAsync(this IAppDbContext db, Actor actor, long classId, string action,
        bool tracking, CancellationToken ct, bool homeroomOnly = false)
    {
        var query = homeroomOnly ? db.HomeroomClassesOf(actor) : db.ClassesOf(actor);
        if (!tracking) query = query.AsNoTracking();
        return await query.SingleOrDefaultAsync(c => c.Id == classId, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, homeroomOnly ? "lớp bạn chủ nhiệm" : "lớp của bạn"));
    }

    private static long RequireTeacher(Actor actor)
    {
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
        return actor.RequireOrganizationId();
    }
}

/// <summary>
/// Học sinh của lớp qua ghi danh. "Đang học" là ghi danh <see cref="EnrollmentStatus.ACTIVE"/> (lớp hiện tại của em: sĩ số, thêm và sửa học sinh,
/// thông báo, đăng nhập). "Thành viên" của lớp gồm cả các em đã học xong lớp (lên lớp) để lớp cũ vẫn xem được kết quả; không gồm em đã chuyển sang lớp khác.
/// </summary>
public static class ClassRoster
{
    /// <summary>Học sinh chưa xóa đang học lớp (ghi danh đang học), gồm cả em đang bị vô hiệu.</summary>
    public static IQueryable<Student> StudentsIn(this IAppDbContext db, long classId) =>
        db.Students.Where(s => s.DeletedAt == null && s.Enrollments.Any(e => e.ClassId == classId && e.Status == EnrollmentStatus.ACTIVE));

    /// <summary>Học sinh chưa xóa còn hoạt động đang học lớp: tính sĩ số.</summary>
    public static IQueryable<Student> ActiveStudentsIn(this IAppDbContext db, long classId) => db.StudentsIn(classId).Where(s => s.IsActive);

    /// <summary>Học sinh chưa xóa còn hoạt động là thành viên của lớp (đang học hoặc đã học xong lớp): mẫu số của thống kê và kết quả.</summary>
    public static IQueryable<Student> MembersOf(this IAppDbContext db, long classId) =>
        db.Students.Where(s => s.DeletedAt == null && s.IsActive
                               && s.Enrollments.Any(e => e.ClassId == classId && e.Status != EnrollmentStatus.TRANSFERRED));

    /// <summary>
    /// Ghi danh đang học của tài khoản học sinh <paramref name="userId"/>: em chưa xóa, còn hoạt động, lớp chưa xóa. Không có dòng nào nghĩa là em không vào khu học được.
    /// </summary>
    public static IQueryable<Enrollment> CurrentEnrollmentOf(this IAppDbContext db, long userId) =>
        db.Enrollments.AsNoTracking().Where(e => e.Status == EnrollmentStatus.ACTIVE && e.Student!.UserId == userId
                                                 && e.Student.DeletedAt == null && e.Student.IsActive && e.Class!.DeletedAt == null);

    /// <summary>Như <see cref="MembersOf(IAppDbContext,long)"/> cho nhiều lớp.</summary>
    public static IQueryable<Student> MembersOf(this IAppDbContext db, IReadOnlyCollection<long> classIds) =>
        db.Students.Where(s => s.DeletedAt == null && s.IsActive
                               && s.Enrollments.Any(e => classIds.Contains(e.ClassId) && e.Status != EnrollmentStatus.TRANSFERRED));
}
