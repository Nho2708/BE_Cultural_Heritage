using DSVHVN.Application.Audit;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Students;

/// <summary>
/// Chuyển lớp và lên lớp: học sinh đổi lớp bằng ghi danh mới, không tạo lại tài khoản; mã học sinh, mật khẩu, lượt làm bài, tiến độ và album giữ nguyên.
/// <list type="bullet">
/// <item>Ai làm được: quản trị trường với mọi lớp của trường; giáo viên khi là giáo viên chủ nhiệm của CẢ lớp đi và lớp đến.</item>
/// <item>Chuyển lớp: một em đang học lớp sang lớp khác cùng trường, cùng năm học, cùng khối; ghi danh cũ kết thúc ở trạng thái đã chuyển lớp.</item>
/// <item>Lên lớp: các em đang học lớp (mặc định tất cả) sang một lớp cùng khối hoặc khối kế tiếp của năm học sau; ghi danh cũ kết thúc ở trạng thái
/// đã học xong lớp, lớp cũ vẫn xem được kết quả của các em.</item>
/// <item>Lớp đến chưa xóa, năm học của lớp đến đang mở, còn chỗ (tối đa 60 học sinh đang hoạt động). Em đang làm dở bài kiểm tra thì chờ em nộp bài.</item>
/// </list>
/// </summary>
public sealed class EnrollmentService(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    public async Task<StudentTransferResultDto> TransferAsync(Actor actor, long classId, long studentId, TransferStudentRequest request, CancellationToken ct)
    {
        const string action = "chuyển lớp";
        var targetId = request.TargetClassId ?? throw AppException.Validation("targetClassId", Messages.Required("lớp chuyển đến"));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var id in new[] { classId, targetId }.Distinct().Order()) await db.LockClassAsync(id, ct);

        var source = await FindClassAsync(actor, classId, action, ct);
        var target = await FindTargetAsync(actor, targetId, ct);
        if (target.Id == source.Id || target.SchoolYearId != source.SchoolYearId)
            throw AppException.Validation("targetClassId", Messages.Invalid("Lớp chuyển đến",
                $"phải là lớp khác của năm học {source.SchoolYear!.Name}. Chuyển sang năm học sau hãy dùng chức năng lên lớp"));
        if (target.Grade != source.Grade)
            throw AppException.Validation("targetClassId", Messages.Invalid("Lớp chuyển đến",
                $"phải là lớp cùng khối {source.Grade} với lớp {source.Name}, lớp {target.Name} thuộc khối {target.Grade}"));
        EnsureYearOpen(target, action);

        var student = await db.StudentsIn(source.Id).Include(s => s.User).SingleOrDefaultAsync(s => s.Id == studentId, ct)
                      ?? throw AppException.NotFound(Messages.NotFound(action, $"học sinh đang học lớp {source.Name}"));
        await EnsureNoAttemptInProgressAsync([student.Id], action, ct);
        await EnsureCapacityAsync(target, student.IsActive ? 1 : 0, action, ct);

        var now = Now;
        await MoveAsync([student.Id], source.Id, target.Id, EnrollmentStatus.TRANSFERRED, now, ct);
        audit.Record(AuditAction.STUDENT_TRANSFERRED, AuditTargets.Students, student.Id, actor,
            oldValue: new { classId = source.Id, className = source.Name },
            newValue: new { classId = target.Id, className = target.Name, studentCode = student.StudentCode });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new StudentTransferResultDto(StudentDto.From(student), source.Id, source.Name, target.Id, target.Name,
            $"Đã chuyển học sinh {student.FullName} từ lớp {source.Name} sang lớp {target.Name}. Tài khoản và kết quả học tập của em giữ nguyên.");
    }

    public async Task<ClassPromotionResultDto> PromoteAsync(Actor actor, long classId, PromoteClassRequest request, CancellationToken ct)
    {
        const string action = "lên lớp";
        var targetId = request.TargetClassId ?? throw AppException.Validation("targetClassId", Messages.Required("lớp lên lớp"));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var id in new[] { classId, targetId }.Distinct().Order()) await db.LockClassAsync(id, ct);

        var source = await FindClassAsync(actor, classId, action, ct);
        var target = await FindTargetAsync(actor, targetId, ct);
        if (target.SchoolYear!.StartDate <= source.SchoolYear!.StartDate)
            throw AppException.Validation("targetClassId", Messages.Invalid("Lớp lên lớp", $"phải là lớp của năm học sau năm học {source.SchoolYear.Name}"));
        if (target.Grade != source.Grade && target.Grade != source.Grade + 1)
            throw AppException.Validation("targetClassId", Messages.Invalid("Lớp lên lớp",
                $"phải là lớp khối {source.Grade} hoặc khối {source.Grade + 1}, lớp {target.Name} thuộc khối {target.Grade}"));
        EnsureYearOpen(target, action);

        var current = await db.StudentsIn(source.Id).Select(s => new { s.Id, s.IsActive }).ToListAsync(ct);
        var chosen = current;
        if (request.StudentIds is { Count: > 0 } ids)
        {
            var wanted = ids.Distinct().ToHashSet();
            chosen = current.Where(s => wanted.Contains(s.Id)).ToList();
            if (chosen.Count != wanted.Count)
                throw AppException.Validation("studentIds", Messages.Invalid("Danh sách học sinh", $"chỉ chọn được học sinh đang học lớp {source.Name}"));
        }
        if (chosen.Count == 0)
            throw AppException.BusinessRule(Messages.Blocked(action, $"Lớp {source.Name} không còn học sinh nào đang học."));

        var movingIds = chosen.Select(s => s.Id).ToList();
        await EnsureNoAttemptInProgressAsync(movingIds, action, ct);
        await EnsureCapacityAsync(target, chosen.Count(s => s.IsActive), action, ct);

        await MoveAsync(movingIds, source.Id, target.Id, EnrollmentStatus.COMPLETED, Now, ct);
        audit.Record(AuditAction.CLASS_PROMOTED, AuditTargets.Classes, source.Id, actor,
            oldValue: new { classId = source.Id, className = source.Name, schoolYear = source.SchoolYear.Name },
            newValue: new { classId = target.Id, className = target.Name, schoolYear = target.SchoolYear.Name, count = movingIds.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var remaining = current.Count - movingIds.Count;
        var message = $"Đã chuyển {movingIds.Count} học sinh lớp {source.Name} lên lớp {target.Name} năm học {target.SchoolYear.Name}. "
                      + "Tài khoản và kết quả học tập của các em giữ nguyên."
                      + (remaining > 0 ? $" Còn {remaining} học sinh ở lại lớp {source.Name}." : string.Empty);
        return new ClassPromotionResultDto(source.Id, source.Name, target.Id, target.Name, movingIds.Count, remaining, message);
    }

    private DateTime Now
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        }
    }

    /// <summary>
    /// Kết thúc ghi danh đang học ở lớp cũ (trạng thái <paramref name="ending"/>) và ghi danh vào lớp mới. Em từng học lớp mới rồi chuyển đi thì dùng lại
    /// dòng ghi danh cũ (mỗi em một dòng cho mỗi lớp).
    /// </summary>
    private async Task MoveAsync(IReadOnlyCollection<long> studentIds, long fromClassId, long toClassId, EnrollmentStatus ending, DateTime now, CancellationToken ct)
    {
        var rows = await db.Enrollments.Where(e => studentIds.Contains(e.StudentId) && (e.ClassId == fromClassId || e.ClassId == toClassId)).ToListAsync(ct);
        foreach (var old in rows.Where(e => e.ClassId == fromClassId && e.Status == EnrollmentStatus.ACTIVE))
        {
            old.Status = ending;
            old.LeftAt = now;
        }
        // Ghi lại trạng thái kết thúc trước để chỉ mục "mỗi em tối đa một ghi danh đang học" không bị vi phạm giữa chừng.
        await db.SaveChangesAsync(ct);

        foreach (var studentId in studentIds)
        {
            var again = rows.FirstOrDefault(e => e.StudentId == studentId && e.ClassId == toClassId);
            if (again is null)
            {
                db.Enrollments.Add(new Enrollment { StudentId = studentId, ClassId = toClassId, EnrolledAt = now, Status = EnrollmentStatus.ACTIVE });
                continue;
            }
            again.Status = EnrollmentStatus.ACTIVE;
            again.EnrolledAt = now;
            again.LeftAt = null;
        }
    }

    /// <summary>Lớp đi: quản trị trường thì mọi lớp chưa xóa của trường; giáo viên thì lớp mình chủ nhiệm.</summary>
    private async Task<SchoolClass> FindClassAsync(Actor actor, long classId, string action, CancellationToken ct)
    {
        var query = ScopeOf(actor).Include(c => c.SchoolYear);
        return await query.SingleOrDefaultAsync(c => c.Id == classId, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, actor.Role == RoleCode.TEACHER ? "lớp bạn chủ nhiệm" : "lớp của trường"));
    }

    /// <summary>Lớp đến phải trong cùng phạm vi với lớp đi; không có thì 400 ở <c>targetClassId</c>.</summary>
    private async Task<SchoolClass> FindTargetAsync(Actor actor, long classId, CancellationToken ct) =>
        await ScopeOf(actor).Include(c => c.SchoolYear).SingleOrDefaultAsync(c => c.Id == classId, ct)
        ?? throw AppException.Validation("targetClassId", Messages.Invalid("Lớp chuyển đến",
            actor.Role == RoleCode.TEACHER ? "chỉ chọn được lớp bạn chủ nhiệm" : "không phải lớp của trường"));

    private IQueryable<SchoolClass> ScopeOf(Actor actor) => actor.Role switch
    {
        RoleCode.TEACHER => db.HomeroomClassesOf(actor),
        RoleCode.ORG_ADMIN => db.Classes.Where(c => c.OrganizationId == actor.RequireOrganizationId() && c.DeletedAt == null),
        _ => throw AppException.Forbidden(Messages.Forbidden),
    };

    private static void EnsureYearOpen(SchoolClass target, string action)
    {
        if (target.SchoolYear!.Status != SchoolYearStatus.ACTIVE)
            throw AppException.BusinessRule(Messages.SchoolYearClosed(action, target.SchoolYear.Name));
    }

    private async Task EnsureCapacityAsync(SchoolClass target, int adding, string action, CancellationToken ct)
    {
        if (adding == 0) return;
        var remaining = ClassRules.MaxActiveStudents - await db.ActiveStudentsIn(target.Id).CountAsync(ct);
        if (remaining >= adding) return;
        throw AppException.BusinessRule(Messages.Blocked(action, remaining <= 0
            ? $"Lớp {target.Name} đã đủ {ClassRules.MaxActiveStudents} học sinh."
            : $"Lớp {target.Name} chỉ còn chỗ cho {remaining} học sinh (tối đa {ClassRules.MaxActiveStudents} học sinh đang hoạt động)."));
    }

    private async Task EnsureNoAttemptInProgressAsync(IReadOnlyCollection<long> studentIds, string action, CancellationToken ct)
    {
        var busy = await db.Attempts.Where(a => studentIds.Contains(a.StudentId) && a.Status == AttemptStatus.IN_PROGRESS)
            .Select(a => a.Student!.FullName).FirstOrDefaultAsync(ct);
        if (busy is not null)
            throw AppException.BusinessRule(Messages.Blocked(action, $"Học sinh {busy} đang làm bài kiểm tra. Hãy chờ em nộp bài hoặc hết giờ."));
    }
}
