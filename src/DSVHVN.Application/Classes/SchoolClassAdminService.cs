using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Identity;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Classes;

/// <summary>Một môn của khối ở một lớp và giáo viên được phân công dạy (chưa phân công thì <see cref="AssignmentId"/> null).</summary>
public sealed record ClassSubjectAssignmentDto(
    int GradeSubjectId,
    string SubjectName,
    bool GradeSubjectIsActive,
    long? AssignmentId,
    long? TeacherId,
    string? TeacherName,
    DateTime? AssignedAt);

/// <summary>Lớp của trường cho quản trị trường: giáo viên chủ nhiệm, sĩ số và phân công giảng dạy từng môn của khối.</summary>
public sealed record SchoolClassRowDto(
    long Id,
    string? Name,
    int Grade,
    int SchoolLevel,
    string SchoolLevelName,
    long SchoolYearId,
    string? SchoolYearName,
    SchoolYearStatus? SchoolYearStatus,
    long HomeroomTeacherId,
    string? HomeroomTeacherName,
    int ActiveStudentCount,
    int MaxStudents,
    IReadOnlyList<ClassSubjectAssignmentDto> Subjects);

public sealed record SchoolClassListDto(IReadOnlyList<SchoolClassRowDto> Items);

/// <summary>Học sinh của lớp cho quản trị trường (chọn em để chuyển lớp, lên lớp): chỉ họ tên, mã học sinh, trạng thái.</summary>
public sealed record SchoolClassStudentDto(long Id, string? StudentCode, string? FullName, bool IsActive, EnrollmentStatus EnrollmentStatus);

public sealed record SchoolClassStudentListDto(long ClassId, string? ClassName, IReadOnlyList<SchoolClassStudentDto> Items);

/// <summary>Phân công một giáo viên của trường dạy một môn của khối cho một lớp.</summary>
public sealed record CreateTeachingAssignmentRequest(long? ClassId, int? GradeSubjectId, long? TeacherId);

/// <summary>Đổi giáo viên của một phân công.</summary>
public sealed record UpdateTeachingAssignmentRequest(long? TeacherId);

public sealed record TeachingAssignmentDto(
    long Id,
    long ClassId,
    string? ClassName,
    int GradeSubjectId,
    string SubjectName,
    long TeacherId,
    string? TeacherName,
    DateTime AssignedAt);

/// <summary>
/// Lớp và phân công giảng dạy của trường (màn hình Lớp và phân công của quản trị trường).
/// <list type="bullet">
/// <item>Xem lớp theo năm học: giáo viên chủ nhiệm, sĩ số, từng môn của khối và giáo viên được phân công; xem học sinh của một lớp.</item>
/// <item>Phân công: giáo viên phải là giáo viên của trường còn hoạt động; môn phải là môn đang dùng của đúng khối của lớp; mỗi môn của lớp một giáo viên (409).
/// Năm học đã đóng thì không đổi phân công (422). Mọi thay đổi ghi nhật ký thao tác.</item>
/// <item>Giáo viên được phân công thấy lớp, giao được bài của môn đó cho lớp và xem kết quả của lớp; giáo viên chủ nhiệm giao được mọi môn của khối.</item>
/// </list>
/// Lớp của trường khác hoặc đã xóa trả 404.
/// </summary>
public sealed class SchoolClassAdminService(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    public async Task<SchoolClassListDto> ListAsync(Actor actor, long? schoolYearId, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        var rows = await db.Classes.AsNoTracking()
            .Where(c => c.OrganizationId == orgId && c.DeletedAt == null && (schoolYearId == null || c.SchoolYearId == schoolYearId))
            .OrderByDescending(c => c.SchoolYear!.StartDate).ThenBy(c => c.Grade).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new
            {
                c.Id, c.Name, c.Grade, c.SchoolYearId, YearName = c.SchoolYear!.Name, YearStatus = c.SchoolYear.Status, c.TeacherId, Homeroom = c.Teacher!.FullName,
                Active = db.Enrollments.Count(e => e.ClassId == c.Id && e.Status == EnrollmentStatus.ACTIVE && e.Student!.DeletedAt == null && e.Student.IsActive),
            })
            .ToListAsync(ct);

        var classIds = rows.Select(r => r.Id).ToList();
        var grades = rows.Select(r => r.Grade).Distinct().ToList();
        var subjects = await db.GradeSubjects.AsNoTracking()
            .Where(gs => grades.Contains(gs.GradeId) && gs.IsActive && gs.Subject!.IsActive)
            .OrderBy(gs => gs.Subject!.SortOrder).ThenBy(gs => gs.Id)
            .Select(gs => new { gs.Id, gs.GradeId, gs.Subject!.Name, gs.Subject.SortOrder })
            .ToListAsync(ct);
        var assignments = await db.TeachingAssignments.AsNoTracking()
            .Where(t => classIds.Contains(t.ClassId))
            .Select(t => new
            {
                t.Id, t.ClassId, t.GradeSubjectId, Subject = t.GradeSubject!.Subject!.Name, t.GradeSubject.Subject.SortOrder,
                Active = t.GradeSubject.IsActive && t.GradeSubject.Subject.IsActive, t.TeacherId, Teacher = t.Teacher!.FullName, t.AssignedAt,
            })
            .ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var mine = assignments.Where(a => a.ClassId == r.Id).ToList();
            var list = subjects.Where(s => s.GradeId == r.Grade)
                .Select(s => (s.SortOrder, Dto: mine.FirstOrDefault(a => a.GradeSubjectId == s.Id) is { } a
                    ? new ClassSubjectAssignmentDto(s.Id, s.Name, true, a.Id, a.TeacherId, a.Teacher, a.AssignedAt)
                    : new ClassSubjectAssignmentDto(s.Id, s.Name, true, null, null, null, null)))
                .Concat(mine.Where(a => subjects.All(s => s.Id != a.GradeSubjectId))
                    .Select(a => (a.SortOrder, Dto: new ClassSubjectAssignmentDto(a.GradeSubjectId, a.Subject, a.Active, a.Id, a.TeacherId, a.Teacher, a.AssignedAt))))
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Dto.GradeSubjectId).Select(x => x.Dto).ToList();
            var level = SchoolClass.SchoolLevelOf(r.Grade);
            return new SchoolClassRowDto(r.Id, r.Name, r.Grade, level, SchoolLevels.NameOf(level), r.SchoolYearId, r.YearName, r.YearStatus,
                r.TeacherId, r.Homeroom, r.Active, ClassRules.MaxActiveStudents, list);
        }).ToList();
        return new SchoolClassListDto(items);
    }

    /// <summary>Học sinh đang học lớp và đã học xong lớp (đã lên lớp), theo họ tên.</summary>
    public async Task<SchoolClassStudentListDto> StudentsAsync(Actor actor, long classId, CancellationToken ct)
    {
        var schoolClass = await FindClassAsync(actor, classId, "xem học sinh của lớp", ct);
        var items = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassId == classId && e.Status != EnrollmentStatus.TRANSFERRED && e.Student!.DeletedAt == null)
            .OrderBy(e => e.Student!.FullName).ThenBy(e => e.Student!.StudentCode)
            .Select(e => new SchoolClassStudentDto(e.StudentId, e.Student!.StudentCode, e.Student.FullName, e.Student.IsActive, e.Status))
            .ToListAsync(ct);
        return new SchoolClassStudentListDto(schoolClass.Id, schoolClass.Name, items);
    }

    public async Task<TeachingAssignmentDto> CreateAssignmentAsync(Actor actor, CreateTeachingAssignmentRequest request, CancellationToken ct)
    {
        const string action = "phân công giảng dạy";
        var errors = new Dictionary<string, string>();
        if (request.ClassId is null) errors["classId"] = Messages.Required("lớp").Text;
        if (request.GradeSubjectId is null) errors["gradeSubjectId"] = Messages.Required("môn học").Text;
        if (request.TeacherId is null) errors["teacherId"] = Messages.Required("giáo viên").Text;
        if (errors.Count > 0) throw new AppException(400, new AppMessage(MessageCodes.Required, errors.Values.First()), errors);

        var schoolClass = await FindClassAsync(actor, request.ClassId!.Value, action, ct);
        EnsureYearOpen(schoolClass, action);
        var gradeSubject = await db.GradeSubjects.AsNoTracking().Include(gs => gs.Subject)
            .SingleOrDefaultAsync(gs => gs.Id == request.GradeSubjectId, ct);
        if (gradeSubject is null || gradeSubject.GradeId != schoolClass.Grade || !gradeSubject.IsActive || gradeSubject.Subject?.IsActive != true)
            throw AppException.Validation("gradeSubjectId", Messages.Invalid("Môn học", $"chỉ chọn được môn đang dùng của khối {schoolClass.Grade}"));
        var teacher = await FindTeacherAsync(schoolClass.OrganizationId, request.TeacherId!.Value, ct);

        async Task<AppException?> TakenAsync()
        {
            var taken = await db.TeachingAssignments.AsNoTracking()
                .Where(t => t.ClassId == schoolClass.Id && t.GradeSubjectId == gradeSubject.Id).Select(t => t.Teacher!.FullName).FirstOrDefaultAsync(ct);
            return taken is null
                ? null
                : AppException.Conflict("gradeSubjectId", new AppMessage(MessageCodes.Duplicate,
                    $"Lớp {schoolClass.Name} đã có giáo viên dạy môn {gradeSubject.Subject!.Name}: {taken}. Hãy đổi giáo viên của phân công đó."));
        }
        if (await TakenAsync() is { } conflict) throw conflict;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = new TeachingAssignment { TeacherId = teacher.Id, ClassId = schoolClass.Id, GradeSubjectId = gradeSubject.Id, AssignedAt = Now };
        db.TeachingAssignments.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Hai yêu cầu cùng phân công một môn của lớp: ràng buộc không trùng chặn bên sau.
            db.TeachingAssignments.Entry(row).State = EntityState.Detached;
            throw await TakenAsync() ?? throw new InvalidOperationException("Không lưu được phân công giảng dạy.");
        }
        audit.Record(AuditAction.TEACHING_ASSIGNED, AuditTargets.TeachingAssignments, row.Id, actor,
            newValue: new { classId = schoolClass.Id, className = schoolClass.Name, gradeSubjectId = gradeSubject.Id, subject = gradeSubject.Subject!.Name, teacherId = teacher.Id, teacherName = teacher.FullName });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new TeachingAssignmentDto(row.Id, schoolClass.Id, schoolClass.Name, gradeSubject.Id, gradeSubject.Subject.Name, teacher.Id, teacher.FullName, row.AssignedAt);
    }

    public async Task<TeachingAssignmentDto> UpdateAssignmentAsync(Actor actor, long id, UpdateTeachingAssignmentRequest request, CancellationToken ct)
    {
        const string action = "đổi giáo viên dạy môn";
        if (request.TeacherId is null) throw AppException.Validation("teacherId", Messages.Required("giáo viên"));
        var row = await FindAssignmentAsync(actor, id, action, ct);
        EnsureYearOpen(row.Class!, action);
        var teacher = await FindTeacherAsync(row.Class!.OrganizationId, request.TeacherId.Value, ct);

        var before = row.TeacherId;
        row.TeacherId = teacher.Id;
        row.AssignedAt = Now;
        audit.Record(AuditAction.TEACHING_ASSIGNED, AuditTargets.TeachingAssignments, row.Id, actor,
            oldValue: new { teacherId = before },
            newValue: new { classId = row.ClassId, className = row.Class.Name, gradeSubjectId = row.GradeSubjectId, subject = row.GradeSubject!.Subject!.Name, teacherId = teacher.Id, teacherName = teacher.FullName });
        await db.SaveChangesAsync(ct);
        return new TeachingAssignmentDto(row.Id, row.ClassId, row.Class.Name, row.GradeSubjectId, row.GradeSubject.Subject.Name, teacher.Id, teacher.FullName, row.AssignedAt);
    }

    /// <summary>Bỏ phân công: giáo viên không còn giao bài môn đó cho lớp; bài đã giao, kết quả của học sinh giữ nguyên.</summary>
    public async Task DeleteAssignmentAsync(Actor actor, long id, CancellationToken ct)
    {
        const string action = "bỏ phân công giảng dạy";
        var row = await FindAssignmentAsync(actor, id, action, ct);
        EnsureYearOpen(row.Class!, action);
        db.TeachingAssignments.Remove(row);
        audit.Record(AuditAction.TEACHING_UNASSIGNED, AuditTargets.TeachingAssignments, row.Id, actor,
            oldValue: new { classId = row.ClassId, className = row.Class!.Name, gradeSubjectId = row.GradeSubjectId, subject = row.GradeSubject!.Subject!.Name, teacherId = row.TeacherId });
        await db.SaveChangesAsync(ct);
    }

    private DateTime Now
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        }
    }

    private static long RequireOrgAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ORG_ADMIN) throw AppException.Forbidden(Messages.Forbidden);
        return actor.RequireOrganizationId();
    }

    private async Task<SchoolClass> FindClassAsync(Actor actor, long classId, string action, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        return await db.Classes.Include(c => c.SchoolYear)
                   .SingleOrDefaultAsync(c => c.Id == classId && c.OrganizationId == orgId && c.DeletedAt == null, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "lớp của trường"));
    }

    private async Task<TeachingAssignment> FindAssignmentAsync(Actor actor, long id, string action, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        return await db.TeachingAssignments
                   .Include(t => t.Class).ThenInclude(c => c!.SchoolYear)
                   .Include(t => t.GradeSubject).ThenInclude(gs => gs!.Subject)
                   .SingleOrDefaultAsync(t => t.Id == id && t.Class!.OrganizationId == orgId && t.Class.DeletedAt == null, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "phân công giảng dạy của trường"));
    }

    private async Task<User> FindTeacherAsync(long orgId, long teacherId, CancellationToken ct) =>
        await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == teacherId && u.OrganizationId == orgId && u.RoleId == Roles.TeacherId
                                                                && u.DeletedAt == null && u.Status == UserStatus.ACTIVE, ct)
        ?? throw AppException.Validation("teacherId", Messages.Invalid("Giáo viên", "chỉ chọn được giáo viên đang hoạt động của trường"));

    private static void EnsureYearOpen(SchoolClass schoolClass, string action)
    {
        if (schoolClass.SchoolYear!.Status != SchoolYearStatus.ACTIVE)
            throw AppException.BusinessRule(Messages.SchoolYearClosed(action, schoolClass.SchoolYear.Name));
    }
}
