using System.Linq.Expressions;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Reconstructions;

/// <summary>
/// Kết quả thẩm định quyết định sự kiện có hiện hay không: lần thẩm định mới nhất là "Không xác nhận" thì sự kiện ẩn khỏi mọi chỗ công khai và khỏi nguồn dùng cho việc
/// mới (chọn mốc cho bài học, học liệu, dữ liệu gửi AI). Chưa thẩm định, "Cần thêm nguồn" và "Đã xác nhận" vẫn hiện. Quản trị hệ thống luôn thấy đủ.
/// Lần mới nhất: ngày thẩm định muộn nhất, bằng nhau thì id lớn hơn.
/// </summary>
public static class EventVisibility
{
    /// <summary>Điều kiện dịch được sang SQL: sự kiện được hiện.</summary>
    public static readonly Expression<Func<TimelineEvent, bool>> Shown = e => !e.Verifications.Any(v =>
        v.Result == VerificationResult.REJECTED
        && !e.Verifications.Any(n => n.VerifiedAt > v.VerifiedAt || (n.VerifiedAt == v.VerifiedAt && n.Id > v.Id)));

    /// <summary>Id các sự kiện đang bị ẩn của những di sản này.</summary>
    public static async Task<IReadOnlySet<long>> HiddenIdsAsync(IAppDbContext db, IReadOnlyCollection<long> heritageIds, CancellationToken ct)
    {
        if (heritageIds.Count == 0) return new HashSet<long>();
        var shown = db.Events.Where(Shown);
        var hidden = await db.Events.AsNoTracking().Where(e => heritageIds.Contains(e.Timeline!.HeritageId) && !shown.Any(s => s.Id == e.Id))
            .Select(e => e.Id).ToListAsync(ct);
        return hidden.ToHashSet();
    }

    /// <summary>Lần thẩm định mới nhất của từng sự kiện của di sản, kèm nguồn đã đối chiếu; sự kiện chưa thẩm định không có trong kết quả.</summary>
    public static async Task<IReadOnlyDictionary<long, EventVerification>> LatestForHeritageAsync(IAppDbContext db, long heritageId, CancellationToken ct)
    {
        var rows = await db.EventVerifications.AsNoTracking().Where(v => v.Event!.Timeline!.HeritageId == heritageId)
            .Include(v => v.References).ThenInclude(r => r.Reference).ToListAsync(ct);
        return rows.GroupBy(v => v.EventId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.VerifiedAt).ThenByDescending(v => v.Id).First());
    }
}
