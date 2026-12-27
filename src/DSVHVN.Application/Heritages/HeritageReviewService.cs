using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Heritages;

public sealed record HeritageReviewRequest(HeritageReviewKind? Kind, HeritageReviewDecision? Decision, string? Reason, string? ReviewerUnit);

public sealed record TeachingLevelsRequest(IReadOnlyList<int>? Levels);

public sealed record HeritageReviewEntryDto(long Id, int Version, HeritageReviewKind Kind, HeritageReviewDecision Decision, string? Reason,
    string? ReviewerName, string ReviewerUnit, DateTime ReviewedAt);

/// <summary>
/// Hồ sơ thẩm định của di sản. <c>Problems</c> là những gì còn chặn việc nộp; <c>PendingEvents</c> là sự kiện chưa có kết quả thẩm định dứt khoát (chặn duyệt chuyên môn);
/// <c>CanReview</c> sai khi người xem là người nộp hoặc đã ghi một lượt của phiên bản hiện tại (<c>AlreadyReviewed</c>). <c>LessonsUsing</c> là số bài học đang dùng di sản, để cảnh báo khi nội dung đổi.
/// </summary>
public sealed record HeritageReviewDto(HeritageReviewStatus? Status, int Version, string? SubmittedByName, DateTime? SubmittedAt, bool CanReview,
    IReadOnlyList<string> Problems, IReadOnlyList<string> PendingEvents, int EventCount, IReadOnlyList<HeritageReviewEntryDto> Entries,
    IReadOnlyList<int> TeachingLevels, int LessonsUsing, bool AlreadyReviewed = false);

/// <summary>
/// Quy trình thẩm định, duyệt và cấp phép giảng dạy di sản: nộp, hai lượt thẩm định (chuyên môn, bản quyền), rồi chọn cấp học được dùng để dạy.
/// <list type="bullet">
/// <item>Nộp được khi đủ điều kiện xuất bản và mọi ảnh, tư liệu có ghi công (tác giả, giấy phép, nguồn).</item>
/// <item>Người nộp không thẩm định hồ sơ của mình; hai lượt của một phiên bản do hai người khác nhau ghi. Mỗi phiên bản có một lượt cho mỗi loại; một lượt trả về hoặc từ chối là cả hồ sơ trả về.</item>
/// <item>Đạt chuyên môn cần mọi sự kiện đã được xác nhận hoặc không xác nhận (sự kiện không xác nhận bị ẩn với khách).</item>
/// <item>Đủ hai lượt đạt thì VERIFIED: xuất bản được và cấp phép giảng dạy được. Mỗi bước ghi nhật ký thao tác.</item>
/// </list>
/// </summary>
public sealed class HeritageReviewService(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    private const int ReasonMaxLength = 1000;
    private const int UnitMaxLength = 255;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<HeritageReviewDto> GetAsync(Actor actor, long heritageId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        return await ToDtoAsync(actor, await db.FindHeritageAsync(heritageId, "xem thẩm định di sản", ct), ct);
    }

    public async Task<HeritageReviewDto> SubmitAsync(Actor actor, long heritageId, CancellationToken ct)
    {
        const string action = "nộp thẩm định di sản";
        EnsureAdmin(actor);
        var heritage = await db.FindHeritageAsync(heritageId, action, ct);
        if (heritage.ReviewStatus is HeritageReviewStatus.SUBMITTED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ đang chờ thẩm định."));
        if (heritage.ReviewStatus is HeritageReviewStatus.VERIFIED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Nội dung hiện tại đã đạt thẩm định."));
        var problems = await ProblemsAsync(heritage, ct);
        if (problems.Count > 0) throw new AppException(422, Messages.NotReady(action, problems));

        heritage.ReviewStatus = HeritageReviewStatus.SUBMITTED;
        heritage.ContentVersion++;
        heritage.SubmittedBy = actor.UserId;
        heritage.SubmittedAt = Now;
        audit.Record(AuditAction.HERITAGE_REVIEW_SUBMITTED, AuditTargets.Heritages, heritage.Id, actor,
            newValue: new { name = heritage.Name, version = heritage.ContentVersion });
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(actor, heritage, ct);
    }

    public async Task<HeritageReviewDto> ReviewAsync(Actor actor, long heritageId, HeritageReviewRequest request, CancellationToken ct)
    {
        const string action = "thẩm định di sản";
        EnsureAdmin(actor);
        if (request.Kind is not { } kind || !Enum.IsDefined(kind)) throw AppException.Validation("kind", Messages.Required("loại thẩm định"));
        if (request.Decision is not { } decision || !Enum.IsDefined(decision)) throw AppException.Validation("decision", Messages.Required("kết quả thẩm định"));
        var unit = Text(request.ReviewerUnit, "reviewerUnit", "Đơn vị của người thẩm định", UnitMaxLength)
                   ?? throw AppException.Validation("reviewerUnit", Messages.Required("đơn vị của người thẩm định"));
        var reason = Text(request.Reason, "reason", "Lý do", ReasonMaxLength);
        if (decision != HeritageReviewDecision.APPROVED && reason is null)
            throw AppException.Validation("reason", Messages.Required("lý do yêu cầu sửa hoặc từ chối"));

        var heritage = await db.FindHeritageAsync(heritageId, action, ct);
        if (heritage.ReviewStatus != HeritageReviewStatus.SUBMITTED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ không ở trạng thái chờ thẩm định."));
        if (heritage.SubmittedBy == actor.UserId)
            throw AppException.BusinessRule(Messages.Blocked(action, "Người nộp không được thẩm định hồ sơ của chính mình."));
        var approved = await db.HeritageReviews.AsNoTracking()
            .Where(r => r.HeritageId == heritageId && r.Version == heritage.ContentVersion).Select(r => new { r.Kind, r.ReviewedBy }).ToListAsync(ct);
        if (approved.Any(r => r.Kind == kind))
            throw AppException.BusinessRule(Messages.Blocked(action, "Lượt thẩm định này đã có kết quả."));
        if (approved.Any(r => r.ReviewedBy == actor.UserId))
            throw AppException.BusinessRule(Messages.Blocked(action, "Bạn đã ghi một lượt của hồ sơ này. Lượt còn lại phải do quản trị khác ghi."));
        if (kind == HeritageReviewKind.EXPERT && decision == HeritageReviewDecision.APPROVED)
        {
            var pending = (await EventsAsync(heritageId, ct)).Pending;
            if (pending.Count > 0)
                throw AppException.BusinessRule(Messages.Blocked("duyệt chuyên môn", $"Còn {pending.Count} sự kiện chưa thẩm định xong: {string.Join(", ", pending.Take(5))}."));
        }

        db.HeritageReviews.Add(new HeritageReview
        {
            HeritageId = heritageId, Version = heritage.ContentVersion, Kind = kind, Decision = decision, Reason = reason,
            ReviewedBy = actor.UserId, ReviewerUnit = unit, ReviewedAt = Now,
        });
        heritage.ReviewStatus = decision switch
        {
            HeritageReviewDecision.REJECTED => HeritageReviewStatus.REJECTED,
            HeritageReviewDecision.NEEDS_REVISION => HeritageReviewStatus.NEEDS_REVISION,
            _ => approved.Count + 1 == Enum.GetValues<HeritageReviewKind>().Length ? HeritageReviewStatus.VERIFIED : HeritageReviewStatus.SUBMITTED,
        };
        audit.Record(AuditAction.HERITAGE_REVIEWED, AuditTargets.Heritages, heritage.Id, actor,
            newValue: new { name = heritage.Name, version = heritage.ContentVersion, kind, decision, reason, unit, status = heritage.ReviewStatus });
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(actor, heritage, ct);
    }

    /// <summary>Chọn các cấp học được dùng di sản để dạy (thay toàn bộ lựa chọn cũ của phiên bản hiện tại; để trống là thu hồi).</summary>
    public async Task<HeritageReviewDto> SetTeachingLevelsAsync(Actor actor, long heritageId, TeachingLevelsRequest request, CancellationToken ct)
    {
        const string action = "cấp phép giảng dạy di sản";
        EnsureAdmin(actor);
        var levels = (request.Levels ?? throw AppException.Validation("levels", Messages.Required("cấp học"))).Distinct().Order().ToList();
        if (levels.Any(l => l is < 1 or > 3)) throw AppException.Validation("levels", Messages.Invalid("Cấp học", "chỉ nhận cấp 1, 2 hoặc 3"));
        var heritage = await db.FindHeritageAsync(heritageId, action, ct);
        if (levels.Count > 0 && heritage.ReviewStatus != HeritageReviewStatus.VERIFIED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Di sản chưa đạt thẩm định chuyên môn và bản quyền."));

        var current = await db.HeritageTeachingApprovals.Where(a => a.HeritageId == heritageId && a.Version == heritage.ContentVersion).ToListAsync(ct);
        var before = current.Select(a => (int)a.Level).Order().ToList();
        db.HeritageTeachingApprovals.RemoveRange(current.Where(a => !levels.Contains(a.Level)));
        foreach (var level in levels.Except(before))
            db.HeritageTeachingApprovals.Add(new HeritageTeachingApproval
            {
                HeritageId = heritageId, Version = heritage.ContentVersion, Level = (byte)level, ApprovedBy = actor.UserId, ApprovedAt = Now,
            });
        if (!before.SequenceEqual(levels))
            audit.Record(AuditAction.HERITAGE_TEACHING_LEVELS_CHANGED, AuditTargets.Heritages, heritage.Id, actor,
                oldValue: new { levels = before }, newValue: new { name = heritage.Name, version = heritage.ContentVersion, levels });
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(actor, heritage, ct);
    }

    // ---- Nội bộ ----

    private async Task<HeritageReviewDto> ToDtoAsync(Actor actor, Heritage heritage, CancellationToken ct)
    {
        var entries = await db.HeritageReviews.AsNoTracking().Where(r => r.HeritageId == heritage.Id)
            .OrderByDescending(r => r.Id)
            .Select(r => new HeritageReviewEntryDto(r.Id, r.Version, r.Kind, r.Decision, r.Reason, r.Reviewer!.FullName, r.ReviewerUnit, r.ReviewedAt))
            .ToListAsync(ct);
        var submitter = heritage.SubmittedBy is { } by
            ? await db.Users.AsNoTracking().Where(u => u.Id == by).Select(u => u.FullName).SingleOrDefaultAsync(ct) : null;
        var events = await EventsAsync(heritage.Id, ct);
        var levels = heritage.ReviewStatus is null or HeritageReviewStatus.VERIFIED
            ? await db.HeritageTeachingApprovals.AsNoTracking().Where(a => a.HeritageId == heritage.Id && a.Version == heritage.ContentVersion)
                .OrderBy(a => a.Level).Select(a => (int)a.Level).ToListAsync(ct)
            : [];
        var lessons = await db.LessonHeritages.CountAsync(l => l.HeritageId == heritage.Id && l.Lesson!.DeletedAt == null, ct);
        var alreadyReviewed = await db.HeritageReviews.AnyAsync(
            r => r.HeritageId == heritage.Id && r.Version == heritage.ContentVersion && r.ReviewedBy == actor.UserId, ct);
        return new HeritageReviewDto(heritage.ReviewStatus, heritage.ContentVersion, submitter, heritage.SubmittedAt, heritage.SubmittedBy != actor.UserId && !alreadyReviewed,
            await ProblemsAsync(heritage, ct), events.Pending, events.Total, entries, levels, lessons, alreadyReviewed);
    }

    private async Task<List<string>> ProblemsAsync(Heritage heritage, CancellationToken ct)
    {
        var media = await db.Media.AsNoTracking()
            .Where(m => m.HeritageId == heritage.Id || m.Event!.Timeline!.HeritageId == heritage.Id).ToListAsync(ct);
        var references = await db.HeritageReferences.CountAsync(r => r.HeritageId == heritage.Id, ct);
        var problems = HeritagePublishing.FindMissing(heritage,
                media.Any(m => m.HeritageId == heritage.Id && HeritageMapper.IsThumbnail(m, heritage.ThumbnailUrl)), references,
                VietnamTime.Today(clock.GetUtcNow()).Year)
            .Select(m => m.Label).ToList();
        var uncredited = media.Count(m => string.IsNullOrWhiteSpace(m.Credit));
        if (uncredited > 0) problems.Add($"ghi công (tác giả, giấy phép, nguồn) của {uncredited} ảnh hoặc tư liệu");
        return problems;
    }

    private async Task<(int Total, List<string> Pending)> EventsAsync(long heritageId, CancellationToken ct)
    {
        var events = await db.Events.AsNoTracking().Where(e => e.Timeline!.HeritageId == heritageId)
            .OrderBy(e => e.StartYear).ThenBy(e => e.Id).Select(e => new { e.Id, e.Name }).ToListAsync(ct);
        var latest = await Reconstructions.EventVerificationService.LatestAsync(db, events.Select(e => e.Id).ToList(), ct);
        return (events.Count, events
            .Where(e => latest.GetValueOrDefault(e.Id)?.Result is not (VerificationResult.CONFIRMED or VerificationResult.REJECTED))
            .Select(e => e.Name ?? string.Empty).ToList());
    }

    private static string? Text(string? value, string field, string label, int max)
    {
        var text = ValidationRules.TrimToNull(value);
        if (text?.Length > max) throw AppException.Validation(field, Messages.Invalid(label, $"tối đa {max} ký tự"));
        return text;
    }

    private static void EnsureAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ADMIN) throw AppException.Forbidden(Messages.Forbidden);
    }
}

/// <summary>
/// Di sản giáo viên được chọn để dạy ở một cấp học: đang xuất bản, nội dung không chờ thẩm định lại, và đã được cấp phép cho cấp đó ở đúng phiên bản hiện tại.
/// Chỉ kiểm khi chọn mới; bài học và câu hỏi đã có giữ nguyên.
/// </summary>
public static class TeachableHeritages
{
    public const string Reason = "chỉ chọn được di sản đã xuất bản và được cấp phép giảng dạy cho cấp học của bài";

    public static IQueryable<Heritage> Query(IAppDbContext db, int minLevel, int maxLevel) => db.Heritages.AsNoTracking()
        .Where(h => h.DeletedAt == null && h.Status == ContentStatus.PUBLISHED
                    && (h.ReviewStatus == null || h.ReviewStatus == HeritageReviewStatus.VERIFIED)
                    && db.HeritageTeachingApprovals.Any(a => a.HeritageId == h.Id && a.Version == h.ContentVersion && a.Level >= minLevel && a.Level <= maxLevel));

    public static async Task<List<long>> KeepAsync(IAppDbContext db, IReadOnlyCollection<long> ids, int level, CancellationToken ct) =>
        await Query(db, level, level).Where(h => ids.Contains(h.Id)).Select(h => h.Id).ToListAsync(ct);
}
