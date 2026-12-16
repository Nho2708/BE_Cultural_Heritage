using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Application.Quizzes;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Lessons;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DSVHVN.Application.Lessons;

/// <summary>
/// Sinh mã bài học cho các lớp đã giao chưa có mã (BH + 6 ký tự, bỏ 0, O, 1, I). Mã không cấp lại, kể cả mã của bài đã xóa hay lớp đã rút.
/// Mỗi lớp thử tối đa 5 mã; hai yêu cầu đồng thời sinh cùng mã thì ràng buộc không trùng chặn một bên, bên đó sinh lại; vẫn trùng thì báo lỗi hệ thống và ghi log.
/// </summary>
public sealed class LessonCodeIssuer(IAppDbContext db, ILessonCodeGenerator generator, ILogger<LessonCodeIssuer> logger)
{
    /// <summary>Gán mã cho các dòng chưa có mã rồi lưu cùng mọi thay đổi đang chờ. Trả số mã đã sinh.</summary>
    public async Task<int> IssueAndSaveAsync(IReadOnlyList<AssignedLesson> rows, CancellationToken ct)
    {
        var missing = rows.Where(r => r.AccessCode is null).ToList();
        for (var round = 1; round <= LessonCodes.MaxGenerateAttempts; round++)
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in missing)
            {
                row.AccessCode = await NewCodeAsync(taken, ct)
                                 ?? throw Fail(row);
                taken.Add(row.AccessCode);
            }
            try
            {
                await db.SaveChangesAsync(ct);
                return missing.Count;
            }
            catch (DbUpdateException ex) when (missing.Count > 0)
            {
                logger.LogWarning(ex, "Mã bài học bị trùng ở lần thử {Attempt}/{Max}, sinh mã khác", round, LessonCodes.MaxGenerateAttempts);
                foreach (var row in missing) row.AccessCode = null;
            }
        }
        throw new InvalidOperationException("Không sinh được mã bài học không trùng.");
    }

    private async Task<string?> NewCodeAsync(HashSet<string> taken, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= LessonCodes.MaxGenerateAttempts; attempt++)
        {
            var code = generator.NewCode();
            if (!taken.Contains(code) && !await db.AssignedLessons.AnyAsync(a => a.AccessCode == code, ct)) return code;
        }
        return null;
    }

    private InvalidOperationException Fail(AssignedLesson row)
    {
        logger.LogError("Không sinh được mã bài học không trùng sau {Max} lần thử cho lớp {ClassId}", LessonCodes.MaxGenerateAttempts, row.ClassId);
        row.AccessCode = null;
        return new InvalidOperationException("Không sinh được mã bài học không trùng.");
    }
}

/// <summary>Đọc các lớp đã được giao bài (chỉ lớp chưa xóa) thành DTO, dùng chung cho chi tiết bài học, danh sách bài đã giao và kế hoạch dạy học.</summary>
internal static class AssignmentReader
{
    public static async Task<List<AssignedLessonDto>> LoadAsync(IAppDbContext db, Actor viewer, IQueryable<AssignedLesson> scope, CancellationToken ct)
    {
        var rows = await scope.AsNoTracking()
            .Where(a => a.Class!.DeletedAt == null)
            .OrderBy(a => a.Class!.Name).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Id, a.PlannedLessonId, a.PlannedLesson!.TeachingPlanId, a.PlannedLesson.LessonId, a.ClassId, ClassName = a.Class!.Name, a.Class.Grade,
                a.Class.SchoolYearId, SchoolYearName = a.Class.SchoolYear!.Name, a.AccessCode, a.OpenAt, a.DueAt, a.AssignedBy,
                AssignedByName = a.Assigner!.FullName, a.AssignedAt, a.NotifiedAt,
                Students = db.Students.Count(s => s.DeletedAt == null && s.IsActive
                                                  && s.Enrollments.Any(e => e.ClassId == a.ClassId && e.Status == EnrollmentStatus.ACTIVE)),
                Opened = db.LessonVisits.Count(v => v.LessonId == a.PlannedLesson.LessonId && v.Student!.DeletedAt == null
                                                    && v.Student.Enrollments.Any(e => e.ClassId == a.ClassId && e.Status != EnrollmentStatus.TRANSFERRED)),
                // Giáo viên chủ nhiệm của lớp hoặc được phân công đúng môn của bài cho lớp.
                CanManage = a.Class.TeacherId == viewer.UserId
                            || a.Class.TeachingAssignments.Any(t => t.TeacherId == viewer.UserId && t.GradeSubjectId == a.PlannedLesson.Lesson!.GradeSubjectId),
            })
            .ToListAsync(ct);
        return rows.Select(r => new AssignedLessonDto(
            r.Id, r.PlannedLessonId, r.TeachingPlanId, r.LessonId, r.ClassId, r.ClassName, r.Grade, r.SchoolYearId, r.SchoolYearName,
            r.AccessCode, PathOf(r.AccessCode), r.OpenAt, r.DueAt, r.AssignedBy, r.AssignedByName, r.AssignedAt, r.NotifiedAt, r.Students, r.Opened, r.CanManage)).ToList();
    }

    /// <summary>Đường dẫn mở bài của web học tập theo mã bài học của lớp.</summary>
    public static string? PathOf(string? code) => code is null ? null : $"/bai-hoc/{code}";
}

/// <summary>
/// Giao bài cho lớp và kế hoạch dạy học (màn hình Giao cho lớp, Kế hoạch dạy học).
/// <list type="bullet">
/// <item>Giáo viên giao bài học ĐÃ XUẤT BẢN của mình cho một hoặc nhiều lớp: lớp phải cùng trường, cùng khối với môn của khối của bài, thuộc năm học đang mở và
/// giáo viên là chủ nhiệm của lớp hoặc được phân công dạy đúng môn của bài cho lớp (<see cref="ClassScope.ClassesTaughtFor"/>). Giao xong, mỗi bài kiểm tra
/// của bài học có thêm một đợt kiểm tra cho lớp mới. Bài vào kế hoạch của (năm học của lớp, môn của khối của bài), thêm cuối nếu chưa có; kế hoạch chưa có thì
/// tạo. Mỗi lớp một mã bài học riêng. Lớp đã được giao thì bỏ qua.</item>
/// <item>Rút bài khỏi một lớp chỉ được khi chưa em nào của lớp mở bài, ghi bài đã học xong hay làm bài kiểm tra của bài (tiến độ của các em không bị mất);
/// đã có thì 422, thầy cô lưu trữ bài học nếu không muốn lớp học tiếp. Mã của lớp đã rút không cấp lại.</item>
/// <item>Kế hoạch dùng chung cho giáo viên cùng trường: mọi giáo viên của trường xem được; giáo viên dạy một lớp cùng khối trong năm học (hoặc có bài trong kế hoạch)
/// thì đổi thứ tự, bật/tắt "Phải học xong bài trước", bỏ bài chưa giao lớp nào khỏi kế hoạch.</item>
/// </list>
/// </summary>
public sealed class TeachingPlanService(IAppDbContext db, RequestValidator validator, LessonCodeIssuer codes, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---- Giao bài cho lớp ----

    public async Task<AssignLessonResultDto> AssignAsync(Actor actor, long lessonId, AssignLessonRequest request, CancellationToken ct)
    {
        const string action = "giao bài cho lớp";
        await validator.EnsureValidAsync(request, ct);
        var orgId = actor.RequireOrganizationId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Khóa trường: hai giáo viên cùng giao bài của cùng môn, cùng năm học thì tạo kế hoạch và xếp thứ tự lần lượt.
        await db.LockOrganizationAsync(orgId, ct);
        var lesson = await db.FindLessonAsync(actor, lessonId, action, tracking: false, ct);
        if (lesson.Status != ContentStatus.PUBLISHED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Chỉ giao được bài học đã xuất bản."));

        var grade = lesson.GradeSubject!.GradeId;
        var ids = request.ClassIds!.Distinct().ToList();
        var classes = await db.Classes.Include(c => c.SchoolYear)
            .Where(c => ids.Contains(c.Id) && c.OrganizationId == orgId && c.DeletedAt == null).ToListAsync(ct);
        if (classes.Count != ids.Count)
            throw AppException.Validation("classIds", Messages.Invalid("Lớp được giao", "có lớp không tồn tại hoặc không thuộc trường của bạn"));
        var taught = (await db.ClassesTaughtFor(actor, lesson.GradeSubjectId).Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        foreach (var c in classes.OrderBy(c => c.Name))
        {
            if (c.Grade != grade)
                throw AppException.Validation("classIds", Messages.LessonAssignClassInvalid(c.Name ?? string.Empty, $"thuộc khối {c.Grade}, khác khối {grade} của bài"));
            if (!taught.Contains(c.Id))
                throw AppException.Validation("classIds", Messages.LessonAssignClassInvalid(c.Name ?? string.Empty,
                    $"không phải lớp bạn chủ nhiệm hoặc được phân công dạy môn {lesson.GradeSubject.Subject?.Name}"));
            if (c.SchoolYear!.Status != SchoolYearStatus.ACTIVE)
                throw AppException.Validation("classIds", Messages.LessonAssignClassInvalid(c.Name ?? string.Empty, $"thuộc năm học {c.SchoolYear.Name} đã đóng"));
        }

        var now = Now;
        var openAt = AssignLessonRequestValidator.ToUtc(request.OpenAt);
        var dueAt = AssignLessonRequestValidator.ToUtc(request.DueAt);
        var created = new List<AssignedLesson>();
        var already = 0;
        foreach (var yearGroup in classes.GroupBy(c => c.SchoolYearId))
        {
            var planned = await PlannedLessonForAsync(actor, yearGroup.Key, lesson, now, ct);
            var existing = await db.AssignedLessons.Where(a => a.PlannedLessonId == planned.Id).Select(a => a.ClassId).ToListAsync(ct);
            foreach (var c in yearGroup)
            {
                if (existing.Contains(c.Id))
                {
                    already++;
                    continue;
                }
                var row = new AssignedLesson
                {
                    PlannedLessonId = planned.Id, ClassId = c.Id, OpenAt = openAt, DueAt = dueAt, AssignedBy = actor.UserId, AssignedAt = now,
                };
                db.AssignedLessons.Add(row);
                created.Add(row);
            }
        }
        await codes.IssueAndSaveAsync(created, ct);
        // Mỗi bài kiểm tra của bài học có đợt cho lớp vừa được giao.
        if (created.Count > 0 && await QuizSessionSync.EnsureForLessonAsync(db, lessonId, now, ct) > 0) await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var all = await AssignmentReader.LoadAsync(db, actor, db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == lessonId), ct);
        var createdIds = created.Select(r => r.Id).ToHashSet();
        var assigned = all.Where(a => createdIds.Contains(a.Id)).ToList();
        var message = Messages.LessonAssigned(assigned.Select(a => (a.ClassName ?? string.Empty, a.AccessCode ?? string.Empty)).ToList(), already);
        return new AssignLessonResultDto(assigned, all, message.Text);
    }

    /// <summary>Bài trong kế hoạch của (năm học, môn của khối của bài): tạo kế hoạch nếu chưa có, thêm bài vào cuối nếu chưa có.</summary>
    private async Task<PlannedLesson> PlannedLessonForAsync(Actor actor, long schoolYearId, Lesson lesson, DateTime now, CancellationToken ct)
    {
        var plan = await db.TeachingPlans.SingleOrDefaultAsync(p => p.SchoolYearId == schoolYearId && p.GradeSubjectId == lesson.GradeSubjectId, ct);
        if (plan is null)
        {
            plan = new TeachingPlan { SchoolYearId = schoolYearId, GradeSubjectId = lesson.GradeSubjectId, CreatedBy = actor.UserId, CreatedAt = now };
            db.TeachingPlans.Add(plan);
            await db.SaveChangesAsync(ct);
        }

        var planned = await db.PlannedLessons.SingleOrDefaultAsync(p => p.TeachingPlanId == plan.Id && p.LessonId == lesson.Id, ct);
        if (planned is not null) return planned;

        var last = await db.PlannedLessons.Where(p => p.TeachingPlanId == plan.Id).MaxAsync(p => (int?)p.SortOrder, ct) ?? 0;
        planned = new PlannedLesson { TeachingPlanId = plan.Id, LessonId = lesson.Id, SortOrder = last + 1, RequiresPrevious = false };
        db.PlannedLessons.Add(planned);
        plan.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return planned;
    }

    /// <summary>Các lớp đang được giao bài của giáo viên (lớp chưa xóa), xếp theo tên lớp.</summary>
    public async Task<AssignedLessonListDto> ListAssignmentsAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        await db.FindLessonAsync(actor, lessonId, "xem các lớp đã giao bài", tracking: false, ct);
        return new AssignedLessonListDto(await AssignmentReader.LoadAsync(db, actor, db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == lessonId), ct));
    }

    /// <summary>Sửa giờ mở, hạn học xong của bài đã giao cho một lớp giáo viên đang dạy.</summary>
    public async Task<AssignedLessonDto> UpdateAssignmentAsync(Actor actor, long assignmentId, UpdateAssignedLessonRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var row = await FindManagedAsync(actor, assignmentId, "sửa giờ mở bài của lớp", ct);
        row.OpenAt = AssignLessonRequestValidator.ToUtc(request.OpenAt);
        row.DueAt = AssignLessonRequestValidator.ToUtc(request.DueAt);
        await db.SaveChangesAsync(ct);
        return (await AssignmentReader.LoadAsync(db, actor, db.AssignedLessons.Where(a => a.Id == assignmentId), ct)).Single();
    }

    /// <summary>
    /// Rút bài khỏi một lớp: chỉ khi chưa em nào (kể cả em đã ngừng hoạt động) của lớp mở bài, ghi bài đã học xong hoặc có lượt làm bài kiểm tra của bài; thông báo đã gửi về bài
    /// cho lớp được xóa theo. Bài vẫn nằm trong kế hoạch.
    /// </summary>
    public async Task WithdrawAsync(Actor actor, long assignmentId, CancellationToken ct)
    {
        const string action = "rút bài khỏi lớp";
        var row = await FindManagedAsync(actor, assignmentId, action, ct);
        var lessonId = await db.PlannedLessons.Where(p => p.Id == row.PlannedLessonId).Select(p => p.LessonId).SingleAsync(ct);
        var classId = row.ClassId;
        var touched = await db.LessonVisits.AnyAsync(v => v.LessonId == lessonId && v.Student!.Enrollments.Any(e => e.ClassId == classId), ct)
                      || await db.LessonCompletions.AnyAsync(c => c.LessonId == lessonId && c.Student!.Enrollments.Any(e => e.ClassId == classId), ct)
                      || await db.Attempts.AnyAsync(a => a.QuizSession!.AssignedLessonId == assignmentId, ct);
        if (touched)
            throw AppException.BusinessRule(Messages.Blocked(action,
                "Đã có học sinh của lớp mở bài hoặc làm bài kiểm tra của bài này; kết quả của các em được giữ nguyên. Nếu không muốn lớp học tiếp, hãy lưu trữ bài học."));

        var notifications = await db.StudentNotifications.Where(n => n.AssignedLessonId == assignmentId).ToListAsync(ct);
        db.StudentNotifications.RemoveRange(notifications);
        // Đợt kiểm tra của lớp (chưa em nào làm) bỏ theo.
        db.QuizSessions.RemoveRange(await db.QuizSessions.Where(x => x.AssignedLessonId == assignmentId).ToListAsync(ct));
        db.AssignedLessons.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Bài đã giao cho lớp mà giáo viên chủ nhiệm hoặc được phân công dạy đúng môn của bài, thuộc bài học chưa xóa của trường mình; không thì 404.
    /// </summary>
    internal async Task<AssignedLesson> FindManagedAsync(Actor actor, long assignmentId, string action, CancellationToken ct)
    {
        var orgId = actor.RequireOrganizationId();
        var taught = db.ClassesTaughtBy(actor);
        return await db.AssignedLessons
                   .Where(a => a.Id == assignmentId
                               && taught.Any(c => c.Id == a.ClassId
                                                  && (c.TeacherId == actor.UserId
                                                      || c.TeachingAssignments.Any(t => t.TeacherId == actor.UserId
                                                                                        && t.GradeSubjectId == a.PlannedLesson!.Lesson!.GradeSubjectId)))
                               && a.PlannedLesson!.Lesson!.OrganizationId == orgId && a.PlannedLesson.Lesson.DeletedAt == null)
                   .SingleOrDefaultAsync(ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "bài đã giao cho lớp của bạn"));
    }

    // ---- Kế hoạch dạy học ----

    /// <summary>
    /// Kế hoạch của trường mà giáo viên liên quan: dạy một lớp cùng khối trong năm học của kế hoạch, hoặc có bài trong kế hoạch. Lọc theo năm học; năm học mới trước.
    /// </summary>
    public async Task<TeachingPlanListDto> ListPlansAsync(Actor actor, long? schoolYearId, CancellationToken ct)
    {
        var orgId = actor.RequireOrganizationId();
        var taught = db.ClassesTaughtBy(actor);
        var plans = db.TeachingPlans.AsNoTracking().Where(p => p.SchoolYear!.OrganizationId == orgId
            && (taught.Any(c => c.SchoolYearId == p.SchoolYearId && c.Grade == p.GradeSubject!.GradeId)
                || p.Lessons.Any(pl => pl.Lesson!.TeacherId == actor.UserId && pl.Lesson.DeletedAt == null)));
        if (schoolYearId is { } y) plans = plans.Where(p => p.SchoolYearId == y);

        var rows = await plans
            .OrderByDescending(p => p.SchoolYear!.StartDate).ThenBy(p => p.GradeSubject!.GradeId).ThenBy(p => p.GradeSubject!.Subject!.SortOrder).ThenBy(p => p.Id)
            .Select(p => new TeachingPlanRowDto(
                p.Id, p.SchoolYearId, p.SchoolYear!.Name, p.SchoolYear.Status, p.GradeSubjectId, p.GradeSubject!.GradeId, p.GradeSubject.Subject!.Name,
                p.Lessons.Count(pl => pl.Lesson!.DeletedAt == null),
                db.AssignedLessons.Where(a => a.PlannedLesson!.TeachingPlanId == p.Id && a.Class!.DeletedAt == null).Select(a => a.ClassId).Distinct().Count(),
                p.UpdatedAt ?? p.CreatedAt))
            .ToListAsync(ct);
        return new TeachingPlanListDto(rows);
    }

    public async Task<TeachingPlanDto> GetPlanAsync(Actor actor, long planId, CancellationToken ct)
    {
        var plan = await FindPlanAsync(actor, planId, "xem kế hoạch dạy học", ct);
        return await BuildAsync(actor, plan.SchoolYearId, plan.GradeSubjectId, plan.Id, ct);
    }

    /// <summary>Kế hoạch theo năm học của trường và môn của khối; chưa có thì trả kế hoạch rỗng (<c>Id</c> null).</summary>
    public async Task<TeachingPlanDto> FindPlanAsync(Actor actor, long? schoolYearId, int? gradeSubjectId, CancellationToken ct)
    {
        const string action = "xem kế hoạch dạy học";
        var orgId = actor.RequireOrganizationId();
        if (schoolYearId is null) throw AppException.Validation("schoolYearId", Messages.Required("năm học"));
        if (gradeSubjectId is null) throw AppException.Validation("gradeSubjectId", Messages.Required("môn học của khối"));
        if (!await db.SchoolYears.AnyAsync(y => y.Id == schoolYearId && y.OrganizationId == orgId, ct))
            throw AppException.NotFound(Messages.SchoolYearNotFound(action));
        if (!await db.GradeSubjects.AnyAsync(g => g.Id == gradeSubjectId, ct))
            throw AppException.NotFound(Messages.GradeSubjectNotFound(action));
        var planId = await db.TeachingPlans.Where(p => p.SchoolYearId == schoolYearId && p.GradeSubjectId == gradeSubjectId)
            .Select(p => (long?)p.Id).SingleOrDefaultAsync(ct);
        return await BuildAsync(actor, schoolYearId.Value, gradeSubjectId.Value, planId, ct);
    }

    /// <summary>Đổi thứ tự: gửi đủ mọi bài (chưa xóa) của kế hoạch theo thứ tự mới; thiếu, thừa hoặc bài của kế hoạch khác thì 400.</summary>
    public async Task<TeachingPlanDto> ReorderAsync(Actor actor, long planId, ReorderTeachingPlanRequest request, CancellationToken ct)
    {
        const string action = "đổi thứ tự bài trong kế hoạch";
        await validator.EnsureValidAsync(request, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockOrganizationAsync(actor.RequireOrganizationId(), ct);
        var plan = await FindEditablePlanAsync(actor, planId, action, ct);
        var items = await db.PlannedLessons.Where(p => p.TeachingPlanId == plan.Id).Include(p => p.Lesson).ToListAsync(ct);
        var visible = items.Where(p => p.Lesson!.DeletedAt == null).ToList();
        var order = request.PlannedLessonIds!;
        if (order.Count != visible.Count || !visible.Select(p => p.Id).ToHashSet().SetEquals(order))
            throw AppException.Validation("plannedLessonIds", Messages.Invalid("Thứ tự bài", "phải gồm đủ mọi bài trong kế hoạch, mỗi bài một lần"));

        var position = 0;
        foreach (var id in order) visible.Single(p => p.Id == id).SortOrder = ++position;
        foreach (var hidden in items.Where(p => p.Lesson!.DeletedAt != null).OrderBy(p => p.SortOrder)) hidden.SortOrder = ++position;
        plan.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await BuildAsync(actor, plan.SchoolYearId, plan.GradeSubjectId, plan.Id, ct);
    }

    /// <summary>Bật/tắt "Phải học xong bài trước". Bài đầu kế hoạch bật cũng được nhưng không khóa gì (không có bài trước).</summary>
    public async Task<TeachingPlanDto> UpdatePlannedLessonAsync(Actor actor, long plannedLessonId, UpdatePlannedLessonRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var planned = await FindPlannedAsync(actor, plannedLessonId, "đổi điều kiện mở bài", ct);
        planned.RequiresPrevious = request.RequiresPrevious!.Value;
        planned.TeachingPlan!.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return await BuildAsync(actor, planned.TeachingPlan.SchoolYearId, planned.TeachingPlan.GradeSubjectId, planned.TeachingPlanId, ct);
    }

    /// <summary>Bỏ bài khỏi kế hoạch khi bài không còn giao cho lớp nào (rút hết lớp trước); còn lớp thì 422.</summary>
    public async Task<TeachingPlanDto> RemovePlannedLessonAsync(Actor actor, long plannedLessonId, CancellationToken ct)
    {
        const string action = "bỏ bài khỏi kế hoạch";
        var planned = await FindPlannedAsync(actor, plannedLessonId, action, ct);
        if (await db.AssignedLessons.AnyAsync(a => a.PlannedLessonId == plannedLessonId, ct))
            throw AppException.BusinessRule(Messages.Blocked(action, "Bài còn đang giao cho lớp. Hãy rút bài khỏi các lớp trước."));
        var plan = planned.TeachingPlan!;
        db.PlannedLessons.Remove(planned);
        plan.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return await BuildAsync(actor, plan.SchoolYearId, plan.GradeSubjectId, plan.Id, ct);
    }

    // ---- Nội bộ ----

    private async Task<TeachingPlan> FindPlanAsync(Actor actor, long planId, string action, CancellationToken ct)
    {
        var orgId = actor.RequireOrganizationId();
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
        return await db.TeachingPlans.Include(p => p.GradeSubject).SingleOrDefaultAsync(p => p.Id == planId && p.SchoolYear!.OrganizationId == orgId, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "kế hoạch dạy học của trường bạn"));
    }

    private async Task<TeachingPlan> FindEditablePlanAsync(Actor actor, long planId, string action, CancellationToken ct)
    {
        var plan = await FindPlanAsync(actor, planId, action, ct);
        if (!await CanEditAsync(actor, plan.Id, plan.SchoolYearId, plan.GradeSubject!.GradeId, ct))
            throw AppException.Forbidden(Messages.Blocked(action, "Bạn không dạy lớp nào của khối này trong năm học của kế hoạch."));
        return plan;
    }

    private async Task<PlannedLesson> FindPlannedAsync(Actor actor, long plannedLessonId, string action, CancellationToken ct)
    {
        var planId = await db.PlannedLessons.Where(p => p.Id == plannedLessonId && p.Lesson!.DeletedAt == null).Select(p => (long?)p.TeachingPlanId).SingleOrDefaultAsync(ct)
                     ?? throw AppException.NotFound(Messages.NotFound(action, "bài trong kế hoạch dạy học"));
        await FindEditablePlanAsync(actor, planId, action, ct);
        return await db.PlannedLessons.Include(p => p.TeachingPlan).SingleAsync(p => p.Id == plannedLessonId, ct);
    }

    /// <summary>Sửa được kế hoạch khi dạy một lớp cùng khối trong năm học của kế hoạch, hoặc có bài (chưa xóa) trong kế hoạch.</summary>
    private async Task<bool> CanEditAsync(Actor actor, long? planId, long schoolYearId, int grade, CancellationToken ct) =>
        await db.ClassesTaughtBy(actor).AnyAsync(c => c.SchoolYearId == schoolYearId && c.Grade == grade, ct)
        || (planId is { } id && await db.PlannedLessons.AnyAsync(p => p.TeachingPlanId == id && p.Lesson!.TeacherId == actor.UserId && p.Lesson.DeletedAt == null, ct));

    private async Task<TeachingPlanDto> BuildAsync(Actor actor, long schoolYearId, int gradeSubjectId, long? planId, CancellationToken ct)
    {
        var year = await db.SchoolYears.AsNoTracking().SingleAsync(y => y.Id == schoolYearId, ct);
        var gradeSubject = await db.GradeSubjects.AsNoTracking().Include(g => g.Subject).SingleAsync(g => g.Id == gradeSubjectId, ct);

        var lessons = planId is { } id
            ? await db.PlannedLessons.AsNoTracking()
                .Where(p => p.TeachingPlanId == id && p.Lesson!.DeletedAt == null)
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new { p.Id, p.LessonId, p.Lesson!.Title, p.Lesson.Status, p.Lesson.TeacherId, TeacherName = p.Lesson.Teacher!.FullName, p.SortOrder, p.RequiresPrevious })
                .ToListAsync(ct)
            : [];
        var plannedIds = lessons.Select(l => l.Id).ToList();
        var assignments = plannedIds.Count == 0
            ? []
            : await AssignmentReader.LoadAsync(db, actor, db.AssignedLessons.Where(a => plannedIds.Contains(a.PlannedLessonId)), ct);
        var byPlanned = assignments.ToLookup(a => a.PlannedLessonId);

        var myClasses = await db.ClassesTaughtFor(actor, gradeSubjectId).AsNoTracking()
            .Where(c => c.SchoolYearId == schoolYearId && c.Grade == gradeSubject.GradeId)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new PlanClassDto(c.Id, c.Name, db.Students.Count(s => s.DeletedAt == null && s.IsActive
                                                                              && s.Enrollments.Any(e => e.ClassId == c.Id && e.Status == EnrollmentStatus.ACTIVE))))
            .ToListAsync(ct);
        var canEdit = myClasses.Count > 0 || lessons.Any(l => l.TeacherId == actor.UserId);

        return new TeachingPlanDto(
            planId, year.Id, year.Name, year.Status, gradeSubject.Id, gradeSubject.GradeId, gradeSubject.Subject!.Name, canEdit,
            lessons.Select(l => new PlannedLessonDto(l.Id, l.LessonId, l.Title, l.Status, l.TeacherId, l.TeacherName, l.TeacherId == actor.UserId,
                l.SortOrder, l.RequiresPrevious, byPlanned[l.Id].ToList())).ToList(),
            myClasses);
    }
}
