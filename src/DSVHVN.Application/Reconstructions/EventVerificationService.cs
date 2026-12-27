using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Application.Heritages;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Reconstructions;

/// <summary>
/// Thẩm định sự kiện của dòng thời gian (quản trị hệ thống ghi hộ người thẩm định; không có vai trò mới).
/// <list type="bullet">
/// <item>Mỗi lần thẩm định có người thẩm định, kết quả (đã xác nhận, không xác nhận, cần thêm nguồn), ghi chú, ngày thẩm định và các nguồn tham chiếu đã đối chiếu.
/// Nguồn phải là nguồn của chính di sản có sự kiện. "Đã xác nhận" cần ít nhất một nguồn; kết quả khác cần ghi chú.</item>
/// <item>Không sửa, không xóa lần thẩm định: lịch sử giữ nguyên, lần mới nhất (ngày thẩm định muộn nhất, cùng ngày thì ghi sau) là trạng thái của sự kiện.</item>
/// <item>Mỗi lần ghi vào nhật ký thao tác <c>EVENT_VERIFIED</c>.</item>
/// </list>
/// </summary>
public sealed class EventVerificationService(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Sự kiện của di sản theo thứ tự dòng thời gian, kèm lần thẩm định mới nhất, số lần thẩm định và số hồ sơ dựng 3D đang dùng.</summary>
    public async Task<IReadOnlyList<HeritageEventVerificationDto>> ListForHeritageAsync(Actor actor, long heritageId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        await db.FindHeritageAsync(heritageId, "xem thẩm định sự kiện", ct);
        var timelines = await db.Timelines.AsNoTracking().Where(t => t.HeritageId == heritageId).ToListAsync(ct);
        var timelineIds = timelines.Select(t => t.Id).ToList();
        var events = await db.Events.AsNoTracking().Where(e => timelineIds.Contains(e.TimelineId)).ToListAsync(ct);
        var eventIds = events.Select(e => e.Id).ToList();
        var latest = await LatestAsync(db, eventIds, ct);
        var counts = await db.EventVerifications.AsNoTracking().Where(v => eventIds.Contains(v.EventId))
            .GroupBy(v => v.EventId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var uses = await db.ReconstructionEvents.AsNoTracking()
            .Where(x => eventIds.Contains(x.EventId) && x.Reconstruction!.DeletedAt == null)
            .GroupBy(x => x.EventId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var byTimeline = events.ToLookup(e => e.TimelineId);
        return HeritageMapper.OrderTimelines(timelines)
            .SelectMany(t => byTimeline[t.Id]
                .OrderBy(e => e.StartYear).ThenBy(e => e.StartMonth ?? 0).ThenBy(e => e.StartDay ?? 0).ThenBy(e => e.SortOrder ?? int.MaxValue).ThenBy(e => e.Id)
                .Select(e => new HeritageEventVerificationDto(e.Id, e.Name, t.Id, t.Name, e.StartYear, TimeText(e),
                    latest.GetValueOrDefault(e.Id), counts.GetValueOrDefault(e.Id), uses.GetValueOrDefault(e.Id))))
            .ToList();
    }

    /// <summary>Lịch sử thẩm định của sự kiện, mới nhất trước.</summary>
    public async Task<IReadOnlyList<EventVerificationDto>> HistoryAsync(Actor actor, long eventId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        await db.FindEventAsync(eventId, "xem lịch sử thẩm định", ct);
        var items = await db.EventVerifications.AsNoTracking().Where(v => v.EventId == eventId)
            .Include(v => v.References).ThenInclude(r => r.Reference)
            .Include(v => v.Recorder)
            .ToListAsync(ct);
        return items.OrderByDescending(v => v.VerifiedAt).ThenByDescending(v => v.Id).Select(ToDto).ToList();
    }

    /// <summary>Ghi một lần thẩm định. 400 khi thiếu người thẩm định, kết quả, ghi chú (kết quả khác xác nhận), nguồn (khi xác nhận), hoặc nguồn không thuộc di sản của sự kiện.</summary>
    public async Task<EventVerificationDto> CreateAsync(Actor actor, long eventId, CreateVerificationRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        var item = await db.FindEventAsync(eventId, "thẩm định sự kiện", ct);
        var heritageId = item.Timeline!.HeritageId;

        var reviewer = Text(request.ReviewerName, "reviewerName", "Người thẩm định", ReconstructionRules.ReviewerNameMaxLength, required: true)!;
        if (request.Result is not { } result) throw AppException.Validation("result", Messages.Required("kết quả thẩm định"));
        var note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength,
            required: result != VerificationResult.CONFIRMED, requiredLabel: "ghi chú (lý do không xác nhận hoặc nguồn còn thiếu)");

        var verifiedAt = request.VerifiedAt?.ToUniversalTime() ?? Now;
        if (verifiedAt > Now.AddMinutes(5))
            throw AppException.Validation("verifiedAt", Messages.Invalid("Ngày thẩm định", "không được sau thời điểm hiện tại"));
        if (verifiedAt.Year < 1900)
            throw AppException.Validation("verifiedAt", Messages.Invalid("Ngày thẩm định", "không hợp lệ"));

        var referenceIds = request.ReferenceIds ?? [];
        if (referenceIds.Count != referenceIds.Distinct().Count())
            throw AppException.Validation("referenceIds", Messages.Invalid("Nguồn đối chiếu", "mỗi nguồn chỉ chọn một lần"));
        if (referenceIds.Count > ReconstructionRules.MaxReferencesPerVerification)
            throw AppException.Validation("referenceIds", Messages.Invalid("Nguồn đối chiếu",
                $"tối đa {ReconstructionRules.MaxReferencesPerVerification} nguồn"));
        if (result == VerificationResult.CONFIRMED && referenceIds.Count == 0)
            throw AppException.Validation("referenceIds", Messages.Required("ít nhất một nguồn đối chiếu để xác nhận sự kiện"));
        var found = await db.HeritageReferences.AsNoTracking()
            .CountAsync(r => referenceIds.Contains(r.Id) && r.HeritageId == heritageId, ct);
        if (found != referenceIds.Count)
            throw AppException.Validation("referenceIds", Messages.Invalid("Nguồn đối chiếu", "chỉ chọn nguồn tham chiếu của chính di sản này"));

        var verification = new EventVerification
        {
            EventId = eventId,
            ReviewerName = reviewer,
            RecordedBy = actor.UserId,
            Result = result,
            Note = note,
            VerifiedAt = verifiedAt,
            References = referenceIds.Select(id => new EventVerificationReference { ReferenceId = id }).ToList(),
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.EventVerifications.Add(verification);
        await db.SaveChangesAsync(ct);
        audit.Record(AuditAction.EVENT_VERIFIED, AuditTargets.EventVerifications, verification.Id, actor, newValue: new
        {
            eventId,
            heritageId,
            reviewer,
            result,
            references = referenceIds,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return (await HistoryAsync(actor, eventId, ct)).Single(v => v.Id == verification.Id);
    }

    /// <summary>
    /// Sự kiện đã xác nhận mà nội dung đổi: ghi thêm một dòng "cần thêm nguồn" vào lịch sử (không sửa dòng cũ), nên hồ sơ di sản chưa duyệt chuyên môn được
    /// và sự kiện chưa làm căn cứ dựng 3D được cho tới khi có người thẩm định lại. Kết quả "không xác nhận" giữ nguyên để sự kiện vẫn ẩn. Người gọi tự lưu.
    /// </summary>
    internal static async Task WithdrawConfirmationAsync(IAppDbContext db, IAuditLogger audit, Actor actor, TimelineEvent item, DateTime now, CancellationToken ct)
    {
        if (!(await LatestAsync(db, [item.Id], ct)).TryGetValue(item.Id, out var latest) || latest.Result != VerificationResult.CONFIRMED) return;
        db.EventVerifications.Add(new EventVerification
        {
            EventId = item.Id, ReviewerName = "Hệ thống", RecordedBy = actor.UserId, Result = VerificationResult.NEEDS_MORE_SOURCES,
            Note = "Nội dung sự kiện đã đổi sau khi xác nhận, cần thẩm định lại.",
            VerifiedAt = latest.VerifiedAt > now ? latest.VerifiedAt : now,
        });
        audit.Record(AuditAction.EVENT_VERIFIED, AuditTargets.EventVerifications, null, actor,
            oldValue: new { result = latest.Result }, newValue: new { eventId = item.Id, result = VerificationResult.NEEDS_MORE_SOURCES, reason = "content_changed" });
    }

    // ---- Dùng chung với hồ sơ dựng 3D ----

    /// <summary>Lần thẩm định mới nhất của từng sự kiện (sự kiện chưa thẩm định không có trong kết quả).</summary>
    internal static async Task<Dictionary<long, VerificationSummaryDto>> LatestAsync(IAppDbContext db, IReadOnlyCollection<long> eventIds, CancellationToken ct)
    {
        if (eventIds.Count == 0) return [];
        var rows = await db.EventVerifications.AsNoTracking().Where(v => eventIds.Contains(v.EventId))
            .Select(v => new { v.Id, v.EventId, v.Result, v.ReviewerName, v.VerifiedAt }).ToListAsync(ct);
        return rows.GroupBy(v => v.EventId).ToDictionary(g => g.Key, g =>
        {
            var v = g.OrderByDescending(x => x.VerifiedAt).ThenByDescending(x => x.Id).First();
            return new VerificationSummaryDto(v.Id, v.Result, ReconstructionRules.Label(v.Result), v.ReviewerName, v.VerifiedAt);
        });
    }

    internal static string TimeText(TimelineEvent e) =>
        HeritageTimeText.EventRange(e.StartYear, e.StartMonth, e.StartDay, e.EndYear, e.EndMonth, e.EndDay);

    // ---- Nội bộ ----

    private static void EnsureAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ADMIN) throw AppException.Forbidden(Messages.Forbidden);
    }

    /// <summary>Cắt khoảng trắng, kiểm bắt buộc và độ dài; trống trả null.</summary>
    internal static string? Text(string? value, string field, string label, int max, bool required = false, string? requiredLabel = null)
    {
        var trimmed = ValidationRules.TrimToNull(value);
        if (trimmed is null)
        {
            if (required) throw AppException.Validation(field, Messages.Required(requiredLabel ?? label.ToLowerInvariant()));
            return null;
        }
        if (trimmed.Length > max) throw AppException.Validation(field, Messages.Invalid(label, $"tối đa {max} ký tự"));
        return trimmed;
    }

    private static EventVerificationDto ToDto(EventVerification v) => new(
        v.Id, v.EventId, v.ReviewerName, v.Result, ReconstructionRules.Label(v.Result), v.Note, v.VerifiedAt, v.CreatedAt, v.RecordedBy, v.Recorder?.FullName,
        v.References.Where(r => r.Reference is not null).OrderBy(r => r.ReferenceId)
            .Select(r => new VerificationReferenceDto(r.ReferenceId, r.Reference!.Title, r.Reference.Url, r.Reference.SourceType)).ToList());
}
