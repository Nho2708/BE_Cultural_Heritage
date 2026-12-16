using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Curriculum;

/// <summary>
/// Danh mục khối và môn học. Mọi nhân viên đã đăng nhập (quản trị hệ thống, quản trị trường, giáo viên) đọc danh mục khối kèm môn của khối;
/// chỉ quản trị hệ thống thấy môn ngừng dùng. Quản trị hệ thống thêm, sửa, ngừng dùng, dùng lại môn học (tên không trùng, không phân biệt hoa thường và dấu)
/// và gắn, bỏ, gắn lại môn cho khối. Không xóa cứng vì chủ đề chương trình (và về sau bài học) trỏ tới môn của khối. Mọi thay đổi ghi nhật ký thao tác.
/// </summary>
public sealed class GradeSubjectService(IAppDbContext db, RequestValidator validator, IAuditLogger audit)
{
    // ---- Danh mục ----

    /// <summary>
    /// Đủ 12 khối, mỗi khối kèm môn của khối. Mặc định chỉ môn của khối đang dùng với môn học đang dùng; quản trị hệ thống gửi
    /// <paramref name="includeInactive"/> = true để thấy cả môn đã bỏ hoặc đã ngừng (vai trò khác bỏ qua tham số này).
    /// </summary>
    public async Task<GradeCatalogDto> GetCatalogAsync(Actor actor, bool includeInactive, CancellationToken ct)
    {
        if (actor.Role is not (RoleCode.ADMIN or RoleCode.ORG_ADMIN or RoleCode.TEACHER)) throw AppException.Forbidden(Messages.Forbidden);
        var all = includeInactive && actor.Role == RoleCode.ADMIN;

        var grades = await db.Grades.AsNoTracking().OrderBy(g => g.Id).ToListAsync(ct);
        var links = await db.GradeSubjects.AsNoTracking()
            .Where(gs => all || (gs.IsActive && gs.Subject!.IsActive))
            .Select(gs => new
            {
                gs.Id, gs.GradeId, gs.SubjectId, SubjectName = gs.Subject!.Name, gs.IsActive, SubjectIsActive = gs.Subject.IsActive, gs.Subject.SortOrder,
                TopicCount = db.CurriculumTopics.Count(t => t.GradeSubjectId == gs.Id && t.IsActive),
            })
            .ToListAsync(ct);
        var byGrade = links.ToLookup(l => l.GradeId);

        return new GradeCatalogDto(grades.Select(g => new GradeCatalogItemDto(g.Id, g.Name, g.SchoolLevel, SchoolLevels.NameOf(g.SchoolLevel),
            byGrade[g.Id].OrderBy(l => l.SortOrder).ThenBy(l => l.SubjectName).ThenBy(l => l.Id)
                .Select(l => new GradeSubjectItemDto(l.Id, l.SubjectId, l.SubjectName, l.IsActive, l.SubjectIsActive, l.TopicCount))
                .ToList())).ToList());
    }

    // ---- Quản trị hệ thống: môn học ----

    /// <summary>Mọi môn học (kể cả đã ngừng) theo thứ tự hiển thị, kèm các khối đang gắn và số chủ đề chương trình (mọi trạng thái).</summary>
    public async Task<AdminSubjectListDto> ListSubjectsAsync(Actor actor, CancellationToken ct)
    {
        EnsureAdmin(actor);
        var subjects = await db.Subjects.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct);
        var ids = subjects.Select(s => s.Id).ToList();
        var details = await DetailsAsync(ids, ct);
        return new AdminSubjectListDto(subjects.Select(s => ToDto(s, details)).ToList());
    }

    /// <summary>Thêm môn học (đang dùng, chưa gắn khối nào). Tên trùng môn khác thì 409. Bỏ trống thứ tự thì xếp sau môn cuối cùng.</summary>
    public async Task<AdminSubjectDto> CreateSubjectAsync(Actor actor, SubjectRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        await validator.EnsureValidAsync(request, ct);
        var name = request.Name!.Trim();
        await EnsureNameFreeAsync(name, exceptId: null, ct);

        var sortOrder = request.SortOrder
                        ?? Math.Min(GradeSubjectRules.MaxSortOrder, (await db.Subjects.MaxAsync(s => (int?)s.SortOrder, ct) ?? 0) + 10);
        var subject = new Subject { Name = name, SortOrder = sortOrder, IsActive = true };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Subjects.Add(subject);
        await db.SaveChangesAsync(ct);
        audit.Record(AuditAction.SUBJECT_CREATED, AuditTargets.Subjects, subject.Id, actor, newValue: new { name, sortOrder });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(subject, new Dictionary<int, SubjectDetail>());
    }

    /// <summary>Sửa tên và thứ tự (bỏ trống thứ tự thì giữ nguyên). Tên trùng môn khác thì 409. Không đổi trạng thái dùng và các khối đang gắn.</summary>
    public async Task<AdminSubjectDto> UpdateSubjectAsync(Actor actor, int id, SubjectRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        await validator.EnsureValidAsync(request, ct);
        var subject = await FindSubjectAsync(id, "sửa môn học", ct);
        var name = request.Name!.Trim();
        await EnsureNameFreeAsync(name, exceptId: id, ct);

        var before = new { name = subject.Name, sortOrder = subject.SortOrder };
        subject.Name = name;
        subject.SortOrder = request.SortOrder ?? subject.SortOrder;
        if (before.name != subject.Name || before.sortOrder != subject.SortOrder)
        {
            audit.Record(AuditAction.SUBJECT_UPDATED, AuditTargets.Subjects, subject.Id, actor, before, new { name = subject.Name, sortOrder = subject.SortOrder });
            await db.SaveChangesAsync(ct);
        }
        return await SubjectDtoAsync(subject, ct);
    }

    /// <summary>
    /// Ngừng dùng môn: môn và các chủ đề của môn ẩn với giáo viên, không gắn được vào khối mới; liên kết và chủ đề cũ giữ nguyên.
    /// Đã ngừng rồi thì không đổi gì.
    /// </summary>
    public Task<AdminSubjectDto> DeactivateSubjectAsync(Actor actor, int id, CancellationToken ct) => SetSubjectActiveAsync(actor, id, false, ct);

    /// <summary>Dùng lại môn đã ngừng. Đang dùng rồi thì không đổi gì.</summary>
    public Task<AdminSubjectDto> ActivateSubjectAsync(Actor actor, int id, CancellationToken ct) => SetSubjectActiveAsync(actor, id, true, ct);

    private async Task<AdminSubjectDto> SetSubjectActiveAsync(Actor actor, int id, bool active, CancellationToken ct)
    {
        EnsureAdmin(actor);
        var subject = await FindSubjectAsync(id, active ? "dùng lại môn học" : "ngừng dùng môn học", ct);
        if (subject.IsActive != active)
        {
            subject.IsActive = active;
            audit.Record(active ? AuditAction.SUBJECT_ACTIVATED : AuditAction.SUBJECT_DEACTIVATED, AuditTargets.Subjects, subject.Id, actor,
                new { isActive = !active }, new { isActive = active, name = subject.Name });
            await db.SaveChangesAsync(ct);
        }
        return await SubjectDtoAsync(subject, ct);
    }

    // ---- Quản trị hệ thống: môn của khối ----

    /// <summary>
    /// Gắn môn đang dùng cho khối. Chưa có liên kết thì tạo mới (<c>Created</c> = true); liên kết đã có nhưng đang bỏ thì gắn lại;
    /// liên kết đang dùng rồi thì 409.
    /// </summary>
    public async Task<(GradeSubjectDto Link, bool Created)> AddGradeSubjectAsync(Actor actor, GradeSubjectRequest request, CancellationToken ct)
    {
        const string action = "gắn môn học cho khối";
        EnsureAdmin(actor);
        await validator.EnsureValidAsync(request, ct);
        var gradeId = (byte)request.GradeId!.Value;
        var subject = await db.Subjects.SingleOrDefaultAsync(s => s.Id == request.SubjectId, ct)
                      ?? throw AppException.NotFound(Messages.SubjectNotFound(action));
        if (!subject.IsActive)
            throw AppException.Validation("subjectId", Messages.Invalid("Môn học", $"môn {subject.Name} đang ngừng dùng"));

        var link = await db.GradeSubjects.Include(gs => gs.Grade).Include(gs => gs.Subject)
            .SingleOrDefaultAsync(gs => gs.GradeId == gradeId && gs.SubjectId == subject.Id, ct);
        if (link is { IsActive: true })
            throw AppException.Conflict("subjectId", Messages.GradeSubjectTaken(subject.Name, gradeId));

        if (link is not null)
        {
            link.IsActive = true;
            audit.Record(AuditAction.GRADE_SUBJECT_ACTIVATED, AuditTargets.GradeSubjects, link.Id, actor,
                new { isActive = false }, new { isActive = true, grade = (int)gradeId, subject = subject.Name });
            await db.SaveChangesAsync(ct);
            return (ToDto(link), false);
        }

        link = new GradeSubject { GradeId = gradeId, SubjectId = subject.Id, IsActive = true, Subject = subject };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GradeSubjects.Add(link);
        await db.SaveChangesAsync(ct);
        audit.Record(AuditAction.GRADE_SUBJECT_ADDED, AuditTargets.GradeSubjects, link.Id, actor,
            newValue: new { grade = (int)gradeId, subjectId = subject.Id, subject = subject.Name });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (ToDto(link), true);
    }

    /// <summary>Bỏ môn khỏi khối (ngừng dùng liên kết): môn và các chủ đề của môn ở khối này ẩn với giáo viên; chủ đề cũ giữ nguyên.</summary>
    public Task<GradeSubjectDto> DeactivateGradeSubjectAsync(Actor actor, int id, CancellationToken ct) => SetGradeSubjectActiveAsync(actor, id, false, ct);

    /// <summary>Gắn lại môn đã bỏ khỏi khối. Môn học đang ngừng dùng thì không gắn lại được (400).</summary>
    public Task<GradeSubjectDto> ActivateGradeSubjectAsync(Actor actor, int id, CancellationToken ct) => SetGradeSubjectActiveAsync(actor, id, true, ct);

    private async Task<GradeSubjectDto> SetGradeSubjectActiveAsync(Actor actor, int id, bool active, CancellationToken ct)
    {
        EnsureAdmin(actor);
        var action = active ? "gắn lại môn học cho khối" : "bỏ môn học khỏi khối";
        var link = await db.GradeSubjects.Include(gs => gs.Grade).Include(gs => gs.Subject).SingleOrDefaultAsync(gs => gs.Id == id, ct)
                   ?? throw AppException.NotFound(Messages.GradeSubjectNotFound(action));
        if (active && !link.Subject!.IsActive)
            throw AppException.Validation("subjectId", Messages.Invalid("Môn học", $"môn {link.Subject.Name} đang ngừng dùng"));
        if (link.IsActive != active)
        {
            link.IsActive = active;
            audit.Record(active ? AuditAction.GRADE_SUBJECT_ACTIVATED : AuditAction.GRADE_SUBJECT_DEACTIVATED, AuditTargets.GradeSubjects, link.Id, actor,
                new { isActive = !active }, new { isActive = active, grade = (int)link.GradeId, subject = link.Subject!.Name });
            await db.SaveChangesAsync(ct);
        }
        return ToDto(link);
    }

    // ---- Nội bộ ----

    private static void EnsureAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ADMIN) throw AppException.Forbidden(Messages.Forbidden);
    }

    private async Task<Subject> FindSubjectAsync(int id, string action, CancellationToken ct) =>
        await db.Subjects.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AppException.NotFound(Messages.SubjectNotFound(action));

    /// <summary>
    /// Tên trùng khi giống tên môn khác sau khi bỏ dấu và chữ hoa. So trong bộ nhớ (danh mục môn nhỏ) để cùng kết quả trên SQL Server và SQLite;
    /// UNIQUE theo collation Vietnamese_CI_AI của CSDL là lớp chặn cuối.
    /// </summary>
    private async Task EnsureNameFreeAsync(string name, int? exceptId, CancellationToken ct)
    {
        var key = SearchText.Fold(name);
        var names = await db.Subjects.AsNoTracking().Where(s => s.Id != exceptId).Select(s => s.Name).ToListAsync(ct);
        // Báo tên môn đang có đúng như đã lưu (người dùng có thể gõ khác dấu, khác hoa thường).
        if (names.FirstOrDefault(n => SearchText.Fold(n) == key) is { } existing)
            throw AppException.Conflict("name", Messages.SubjectTaken(existing));
    }

    private sealed record SubjectDetail(IReadOnlyList<int> Grades, int TopicCount);

    private async Task<Dictionary<int, SubjectDetail>> DetailsAsync(IReadOnlyCollection<int> subjectIds, CancellationToken ct)
    {
        if (subjectIds.Count == 0) return [];
        var ids = subjectIds.ToList();
        var links = await db.GradeSubjects.AsNoTracking().Where(gs => ids.Contains(gs.SubjectId))
            .Select(gs => new { gs.SubjectId, gs.GradeId, gs.IsActive, Topics = db.CurriculumTopics.Count(t => t.GradeSubjectId == gs.Id) })
            .ToListAsync(ct);
        return links.GroupBy(l => l.SubjectId).ToDictionary(g => g.Key, g => new SubjectDetail(
            g.Where(l => l.IsActive).Select(l => (int)l.GradeId).Order().ToList(), g.Sum(l => l.Topics)));
    }

    private async Task<AdminSubjectDto> SubjectDtoAsync(Subject subject, CancellationToken ct) =>
        ToDto(subject, await DetailsAsync([subject.Id], ct));

    private static AdminSubjectDto ToDto(Subject s, IReadOnlyDictionary<int, SubjectDetail> details)
    {
        var detail = details.GetValueOrDefault(s.Id);
        return new AdminSubjectDto(s.Id, s.Name, s.IsActive, s.SortOrder, detail?.Grades ?? [], detail?.TopicCount ?? 0, s.CreatedAt, s.UpdatedAt);
    }

    private static GradeSubjectDto ToDto(GradeSubject link) =>
        new(link.Id, link.GradeId, link.Grade?.Name ?? GradeSubjectRules.GradeName(link.GradeId), link.SubjectId, link.Subject!.Name, link.IsActive,
            link.Subject.IsActive);
}
