using System.Globalization;
using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Classes;

/// <summary>
/// Thêm hoặc sửa năm học: tên dạng YYYY-YYYY gồm hai năm liên tiếp (bắt buộc), ngày bắt đầu và ngày kết thúc (dạng yyyy-MM-dd, không bắt buộc).
/// Thêm mà bỏ trống ngày thì lấy 05/09 năm đầu và 31/05 năm sau; sửa mà bỏ trống ngày thì giữ ngày cũ.
/// </summary>
public sealed record SchoolYearRequest(string? Name, DateOnly? StartDate, DateOnly? EndDate);

/// <summary>
/// Năm học của trường. <c>ClassCount</c>: với quản trị trường là số lớp chưa xóa của cả trường trong năm học; với giáo viên là số lớp của chính mình.
/// <c>Status</c>: ACTIVE (đang mở, nhận lớp mới) hoặc CLOSED (đã đóng).
/// </summary>
public sealed record SchoolYearDto(
    long Id,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    SchoolYearStatus Status,
    int ClassCount,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record SchoolYearListDto(IReadOnlyList<SchoolYearDto> Items);

public sealed class SchoolYearRequestValidator : AbstractValidator<SchoolYearRequest>
{
    public SchoolYearRequestValidator()
    {
        RuleFor(x => x.Name).Cascade(CascadeMode.Stop)
            .RequiredField("năm học")
            .Must(SchoolYearPolicy.IsSatisfiedBy)
            .WithAppMessage(Messages.Invalid("Năm học", "phải đúng dạng YYYY-YYYY gồm hai năm liên tiếp, ví dụ 2026-2027"));
    }
}

/// <summary>
/// Năm học của trường (màn hình Năm học của quản trị trường): danh sách, thêm, sửa ngày (và tên khi năm học chưa có lớp), đóng, mở lại.
/// Giáo viên chỉ đọc danh sách năm học của trường mình để chọn khi tạo lớp. Năm học của trường khác trả 404 như không tồn tại.
/// Tên không trùng trong trường; ngày bắt đầu nằm trong năm đầu, ngày kết thúc nằm trong năm sau và sau ngày bắt đầu.
/// Năm học đã đóng không nhận lớp mới nhưng giữ nguyên các lớp cũ. Mọi thay đổi ghi nhật ký thao tác.
/// </summary>
public sealed class SchoolYearService(IAppDbContext db, RequestValidator validator, IAuditLogger audit)
{
    /// <summary>Năm học của trường, mới nhất trước; quản trị trường đếm mọi lớp của trường, giáo viên chỉ đếm lớp của mình. Lọc theo trạng thái nếu có.</summary>
    public async Task<SchoolYearListDto> ListAsync(Actor actor, SchoolYearStatus? status, CancellationToken ct)
    {
        if (actor.Role is not (RoleCode.ORG_ADMIN or RoleCode.TEACHER)) throw AppException.Forbidden(Messages.Forbidden);
        var orgId = actor.RequireOrganizationId();
        var teacherId = actor.Role == RoleCode.TEACHER ? actor.UserId : (long?)null;

        var rows = await db.SchoolYears.AsNoTracking()
            .Where(y => y.OrganizationId == orgId && (status == null || y.Status == status))
            .OrderByDescending(y => y.StartDate).ThenByDescending(y => y.Name).ThenByDescending(y => y.Id)
            .Select(y => new
            {
                Year = y,
                Classes = db.Classes.Count(c => c.SchoolYearId == y.Id && c.DeletedAt == null
                    && (teacherId == null || c.TeacherId == teacherId || c.TeachingAssignments.Any(t => t.TeacherId == teacherId))),
            })
            .ToListAsync(ct);
        return new SchoolYearListDto(rows.Select(r => ToDto(r.Year, r.Classes)).ToList());
    }

    /// <summary>Thêm năm học đang mở cho trường của quản trị trường. Trùng tên năm học đã có của trường thì 409.</summary>
    public async Task<SchoolYearDto> CreateAsync(Actor actor, SchoolYearRequest request, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        await validator.EnsureValidAsync(request, ct);
        var name = request.Name!.Trim();
        var firstYear = SchoolYearPolicy.FirstYearOf(name)!.Value;
        var start = request.StartDate ?? SchoolYearPolicy.DefaultStartDate(firstYear);
        var end = request.EndDate ?? SchoolYearPolicy.DefaultEndDate(firstYear);
        EnsureDatesFit(firstYear, start, end);
        if (await db.SchoolYears.AnyAsync(y => y.OrganizationId == orgId && y.Name == name, ct))
            throw AppException.Conflict("name", Messages.SchoolYearTaken(name));

        var year = new SchoolYear { OrganizationId = orgId, Name = name, StartDate = start, EndDate = end, Status = SchoolYearStatus.ACTIVE };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SchoolYears.Add(year);
        await db.SaveChangesAsync(ct);
        audit.Record(AuditAction.SCHOOL_YEAR_CREATED, AuditTargets.SchoolYears, year.Id, actor, newValue: Snapshot(year));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(year, 0);
    }

    /// <summary>
    /// Sửa ngày bắt đầu, ngày kết thúc (bỏ trống thì giữ ngày cũ) và tên. Đổi tên chỉ được khi năm học chưa có lớp nào (kể cả lớp đã xóa), vì tên là năm của các lớp:
    /// đã có lớp thì 422. Tên trùng năm học khác của trường thì 409.
    /// </summary>
    public async Task<SchoolYearDto> UpdateAsync(Actor actor, long id, SchoolYearRequest request, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        await validator.EnsureValidAsync(request, ct);
        var year = await FindAsync(orgId, id, "sửa năm học", ct);
        var name = request.Name!.Trim();
        var firstYear = SchoolYearPolicy.FirstYearOf(name)!.Value;
        var start = request.StartDate ?? year.StartDate;
        var end = request.EndDate ?? year.EndDate;
        EnsureDatesFit(firstYear, start, end);

        if (name != year.Name)
        {
            var classes = await db.Classes.CountAsync(c => c.SchoolYearId == year.Id, ct);
            if (classes > 0) throw AppException.BusinessRule(Messages.SchoolYearRenameBlocked(year.Name, classes));
            if (await db.SchoolYears.AnyAsync(y => y.OrganizationId == orgId && y.Name == name && y.Id != year.Id, ct))
                throw AppException.Conflict("name", Messages.SchoolYearTaken(name));
        }

        var before = Snapshot(year);
        var changed = name != year.Name || start != year.StartDate || end != year.EndDate;
        year.Name = name;
        year.StartDate = start;
        year.EndDate = end;
        if (changed)
        {
            audit.Record(AuditAction.SCHOOL_YEAR_UPDATED, AuditTargets.SchoolYears, year.Id, actor, before, Snapshot(year));
            await db.SaveChangesAsync(ct);
        }
        return await DtoAsync(year, ct);
    }

    /// <summary>Đóng năm học: không nhận lớp mới, các lớp cũ giữ nguyên và vẫn học được. Đã đóng thì không đổi gì.</summary>
    public Task<SchoolYearDto> CloseAsync(Actor actor, long id, CancellationToken ct) => SetStatusAsync(actor, id, SchoolYearStatus.CLOSED, ct);

    /// <summary>Mở lại năm học đã đóng. Đang mở thì không đổi gì.</summary>
    public Task<SchoolYearDto> ReopenAsync(Actor actor, long id, CancellationToken ct) => SetStatusAsync(actor, id, SchoolYearStatus.ACTIVE, ct);

    private async Task<SchoolYearDto> SetStatusAsync(Actor actor, long id, SchoolYearStatus status, CancellationToken ct)
    {
        var orgId = RequireOrgAdmin(actor);
        var year = await FindAsync(orgId, id, status == SchoolYearStatus.CLOSED ? "đóng năm học" : "mở lại năm học", ct);
        if (year.Status != status)
        {
            var before = year.Status;
            year.Status = status;
            audit.Record(status == SchoolYearStatus.CLOSED ? AuditAction.SCHOOL_YEAR_CLOSED : AuditAction.SCHOOL_YEAR_REOPENED,
                AuditTargets.SchoolYears, year.Id, actor, new { status = before.ToString() }, new { status = status.ToString(), name = year.Name });
            await db.SaveChangesAsync(ct);
        }
        return await DtoAsync(year, ct);
    }

    private static long RequireOrgAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ORG_ADMIN) throw AppException.Forbidden(Messages.Forbidden);
        return actor.RequireOrganizationId();
    }

    private async Task<SchoolYear> FindAsync(long orgId, long id, string action, CancellationToken ct) =>
        await db.SchoolYears.SingleOrDefaultAsync(y => y.Id == id && y.OrganizationId == orgId, ct)
        ?? throw AppException.NotFound(Messages.SchoolYearNotFound(action));

    private static void EnsureDatesFit(int firstYear, DateOnly start, DateOnly end)
    {
        if (start.Year != firstYear)
            throw AppException.Validation("startDate", Messages.Invalid("Ngày bắt đầu", $"phải nằm trong năm {firstYear}"));
        if (!SchoolYearPolicy.DatesFit(firstYear, start, end))
            throw AppException.Validation("endDate", Messages.Invalid("Ngày kết thúc", $"phải nằm trong năm {firstYear + 1} và sau ngày bắt đầu"));
    }

    private async Task<SchoolYearDto> DtoAsync(SchoolYear year, CancellationToken ct) =>
        ToDto(year, await db.Classes.CountAsync(c => c.SchoolYearId == year.Id && c.DeletedAt == null, ct));

    private static SchoolYearDto ToDto(SchoolYear y, int classCount) =>
        new(y.Id, y.Name, y.StartDate, y.EndDate, y.Status, classCount, y.CreatedAt, y.UpdatedAt);

    private static object Snapshot(SchoolYear y) => new
    {
        name = y.Name, startDate = y.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        endDate = y.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), status = y.Status.ToString(),
    };
}
