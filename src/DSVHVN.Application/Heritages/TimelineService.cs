using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Application.Translations;
using DSVHVN.Domain.Heritages;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Heritages;

/// <summary>
/// Timeline theo từng di sản (không có trục thời gian chung): giai đoạn của di sản và sự kiện của giai đoạn.
/// Thêm, sửa, xóa, sắp xếp. Xóa giai đoạn xóa luôn sự kiện và ảnh của sự kiện; xóa sự kiện xóa luôn ảnh của sự kiện.
/// </summary>
public sealed class TimelineService(IAppDbContext db, RequestValidator validator, IAuditLogger audit, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---- Giai đoạn ----

    public async Task<TimelineDto> CreateTimelineAsync(long heritageId, TimelineRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var heritage = await db.FindHeritageAsync(heritageId, "thêm giai đoạn", ct);
        heritage.EnsureContentEditable("thêm giai đoạn");
        var timeline = new Timeline
        {
            HeritageId = heritageId,
            Name = request.Name!.Trim(),
            Description = ValidationRules.TrimToNull(request.Description),
            StartYear = request.StartYear,
            EndYear = request.EndYear,
            SortOrder = request.SortOrder ?? await NextTimelineOrderAsync(heritageId, ct),
        };
        db.Timelines.Add(timeline);
        heritage.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
        await TranslationOutdated.MarkAsync(db, heritageId, ct);
        return HeritageMapper.ToDto(timeline, [], Array.Empty<Media>().ToLookup(m => m.Id));
    }

    public async Task<TimelineDto> UpdateTimelineAsync(long timelineId, TimelineRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var timeline = await db.FindTimelineAsync(timelineId, "sửa giai đoạn", ct);
        timeline.Heritage!.EnsureContentEditable("sửa giai đoạn");
        var textBefore = (timeline.Name, timeline.Description);
        timeline.Name = request.Name!.Trim();
        timeline.Description = ValidationRules.TrimToNull(request.Description);
        timeline.StartYear = request.StartYear;
        timeline.EndYear = request.EndYear;
        if (request.SortOrder is not null) timeline.SortOrder = request.SortOrder;
        timeline.Heritage!.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
        if (textBefore != (timeline.Name, timeline.Description)) await TranslationOutdated.MarkAsync(db, timeline.HeritageId, ct);
        return await LoadTimelineAsync(timelineId, ct);
    }

    public async Task DeleteTimelineAsync(long timelineId, CancellationToken ct)
    {
        var timeline = await db.FindTimelineAsync(timelineId, "xóa giai đoạn", ct);
        timeline.Heritage!.EnsureContentEditable("xóa giai đoạn");
        var events = await db.Events.Where(e => e.TimelineId == timelineId).ToListAsync(ct);
        var eventIds = events.Select(e => e.Id).ToList();
        await ReleaseFromReconstructionsAsync(eventIds, "xóa giai đoạn", ct);
        var eventMedia = await db.Media.Where(m => m.EventId != null && eventIds.Contains(m.EventId.Value)).ToListAsync(ct);
        await DSVHVN.Application.Resources.LearningResourceLinks.DetachMediaAsync(db, eventMedia.Select(m => m.Id).ToList(), ct);
        db.Media.RemoveRange(eventMedia);
        await DetachFromLessonsAsync(eventIds, ct);
        db.Events.RemoveRange(events);
        db.Timelines.Remove(timeline);
        timeline.Heritage!.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Mốc thời gian của bài học có thể nối tới sự kiện của di sản (<c>lesson_sections.event_id</c>). Xóa sự kiện thì mốc trong bài giữ nguyên
    /// năm và nội dung, chỉ gỡ liên kết tới sự kiện đã xóa.
    /// </summary>
    private async Task DetachFromLessonsAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct)
    {
        var linked = await db.LessonSections.Where(s => s.EventId != null && eventIds.Contains(s.EventId.Value)).ToListAsync(ct);
        foreach (var section in linked) section.EventId = null;
    }

    /// <summary>
    /// Sự kiện đang là căn cứ của một hồ sơ dựng 3D (chưa xóa) thì không xóa được; dòng nối của hồ sơ đã xóa được gỡ. Lịch sử thẩm định của sự kiện bị xóa theo (CSDL tự xóa).
    /// </summary>
    private async Task ReleaseFromReconstructionsAsync(IReadOnlyCollection<long> eventIds, string action, CancellationToken ct)
    {
        if (eventIds.Count == 0) return;
        var links = await db.ReconstructionEvents.Include(x => x.Reconstruction).Where(x => eventIds.Contains(x.EventId)).ToListAsync(ct);
        var active = links.Where(x => x.Reconstruction!.DeletedAt == null).Select(x => x.Reconstruction!.Title).Distinct().ToList();
        if (active.Count > 0)
            throw AppException.BusinessRule(Messages.Blocked(action,
                $"Sự kiện đang là căn cứ của hồ sơ dựng 3D \"{string.Join("\", \"", active)}\". Hãy gỡ sự kiện khỏi hồ sơ hoặc xóa hồ sơ trước."));
        db.ReconstructionEvents.RemoveRange(links);
    }

    /// <summary>Đặt thứ tự các giai đoạn của di sản: <c>Ids</c> là toàn bộ giai đoạn theo thứ tự hiển thị mới; thứ tự lưu là 1, 2, 3...</summary>
    public async Task<IReadOnlyList<TimelineDto>> ReorderTimelinesAsync(long heritageId, OrderRequest request, CancellationToken ct)
    {
        var heritage = await db.FindHeritageAsync(heritageId, "sắp xếp giai đoạn", ct);
        var timelines = await db.Timelines.Where(t => t.HeritageId == heritageId).ToListAsync(ct);
        var ids = HeritageLookup.ValidateOrder(request, timelines.Select(t => t.Id).ToList(), "giai đoạn");
        for (var i = 0; i < ids.Count; i++) timelines.Single(t => t.Id == ids[i]).SortOrder = i + 1;
        heritage.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return await LoadTimelinesAsync(heritageId, ct);
    }

    // ---- Sự kiện ----

    public async Task<EventDto> CreateEventAsync(long timelineId, EventRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var timeline = await db.FindTimelineAsync(timelineId, "thêm sự kiện", ct);
        timeline.Heritage!.EnsureContentEditable("thêm sự kiện");
        var item = new TimelineEvent { TimelineId = timelineId };
        ApplyEvent(item, request);
        item.SortOrder = request.SortOrder ?? await NextEventOrderAsync(timelineId, ct);
        db.Events.Add(item);
        timeline.Heritage!.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
        await TranslationOutdated.MarkAsync(db, timeline.HeritageId, ct);
        return HeritageMapper.ToDto(item, []);
    }

    /// <summary>Sửa sự kiện. Đổi tên, mô tả hoặc thời gian của sự kiện đã xác nhận thì xác nhận cũ hết hiệu lực, phải thẩm định lại sự kiện.</summary>
    public async Task<EventDto> UpdateEventAsync(Actor actor, long eventId, EventRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var item = await db.FindEventAsync(eventId, "sửa sự kiện", ct);
        item.Timeline!.Heritage!.EnsureContentEditable("sửa sự kiện");
        var textBefore = (item.Name, item.Description);
        var factsBefore = VerifiedFacts(item);
        ApplyEvent(item, request);
        if (factsBefore != VerifiedFacts(item)) await Reconstructions.EventVerificationService.WithdrawConfirmationAsync(db, audit, actor, item, Now, ct);
        if (request.SortOrder is not null) item.SortOrder = request.SortOrder;
        item.Timeline!.Heritage!.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
        if (textBefore != (item.Name, item.Description)) await TranslationOutdated.MarkAsync(db, item.Timeline.HeritageId, ct);
        var media = await db.Media.AsNoTracking().Where(m => m.EventId == eventId).ToListAsync(ct);
        return HeritageMapper.ToDto(item, media);
    }

    public async Task DeleteEventAsync(long eventId, CancellationToken ct)
    {
        var item = await db.FindEventAsync(eventId, "xóa sự kiện", ct);
        item.Timeline!.Heritage!.EnsureContentEditable("xóa sự kiện");
        await ReleaseFromReconstructionsAsync([eventId], "xóa sự kiện", ct);
        var eventMedia = await db.Media.Where(m => m.EventId == eventId).ToListAsync(ct);
        await DSVHVN.Application.Resources.LearningResourceLinks.DetachMediaAsync(db, eventMedia.Select(m => m.Id).ToList(), ct);
        db.Media.RemoveRange(eventMedia);
        await DetachFromLessonsAsync([eventId], ct);
        db.Events.Remove(item);
        item.Timeline!.Heritage!.ContentChanged(Now);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Đặt thứ tự các sự kiện của giai đoạn (có tác dụng khi nhiều sự kiện cùng năm, tháng, ngày).</summary>
    public async Task<IReadOnlyList<EventDto>> ReorderEventsAsync(long timelineId, OrderRequest request, CancellationToken ct)
    {
        var timeline = await db.FindTimelineAsync(timelineId, "sắp xếp sự kiện", ct);
        var events = await db.Events.Where(e => e.TimelineId == timelineId).ToListAsync(ct);
        var ids = HeritageLookup.ValidateOrder(request, events.Select(e => e.Id).ToList(), "sự kiện");
        for (var i = 0; i < ids.Count; i++) events.Single(e => e.Id == ids[i]).SortOrder = i + 1;
        timeline.Heritage!.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return (await LoadTimelineAsync(timelineId, ct)).Events;
    }

    // ---- Nội bộ ----

    /// <summary>Những gì người thẩm định đối chiếu với nguồn (mô hình 3D và thứ tự không tính).</summary>
    private static (string?, string?, int, short?, short?, int?, short?, short?) VerifiedFacts(TimelineEvent e) =>
        (e.Name, e.Description, e.StartYear, e.StartMonth, e.StartDay, e.EndYear, e.EndMonth, e.EndDay);

    private static void ApplyEvent(TimelineEvent item, EventRequest r)
    {
        item.Name = r.Name!.Trim();
        item.Description = ValidationRules.TrimToNull(r.Description);
        item.StartYear = r.StartYear!.Value;
        item.StartMonth = r.StartMonth;
        item.StartDay = r.StartDay;
        item.EndYear = r.EndYear;
        item.EndMonth = r.EndYear is null ? null : r.EndMonth;
        item.EndDay = r.EndYear is null ? null : r.EndDay;

        if (r.ClearModel3d)
        {
            item.Model3dTitle = null;
            item.Model3dFormat = null;
            item.Model3dUrl = null;
            item.Model3dConfigJson = null;
        }
        else if (!string.IsNullOrWhiteSpace(r.Model3dFormat))
        {
            var fmt = r.Model3dFormat.Trim().ToUpperInvariant();
            if (fmt == "THREEJS")
            {
                var configJson = r.Model3dConfigJson?.Trim();
                var tpl = DSVHVN.Domain.Rules.HeritageModelRules.ExtractThreeJsTemplate(configJson);
                if (tpl is null)
                    throw AppException.Validation("model3dConfigJson", Messages.Invalid("Cấu hình 3D Three.js", "phải là JSON hợp lệ"));
                item.Model3dFormat = "THREEJS";
                item.Model3dTitle = ValidationRules.TrimToNull(r.Model3dTitle);
                item.Model3dUrl = $"threejs://{tpl}";
                item.Model3dConfigJson = configJson;
            }
            else if (fmt == "GLB")
            {
                if (string.IsNullOrWhiteSpace(r.Model3dUrl))
                    throw AppException.Validation("model3dUrl", Messages.Required("đường dẫn tệp .glb"));
                item.Model3dFormat = "GLB";
                item.Model3dTitle = ValidationRules.TrimToNull(r.Model3dTitle);
                item.Model3dUrl = r.Model3dUrl.Trim();
                item.Model3dConfigJson = null;
            }
        }
    }

    private async Task<int> NextTimelineOrderAsync(long heritageId, CancellationToken ct) =>
        (await db.Timelines.Where(t => t.HeritageId == heritageId).MaxAsync(t => (int?)t.SortOrder, ct) ?? 0) + 1;

    private async Task<int> NextEventOrderAsync(long timelineId, CancellationToken ct) =>
        (await db.Events.Where(e => e.TimelineId == timelineId).MaxAsync(e => (int?)e.SortOrder, ct) ?? 0) + 1;

    private async Task<IReadOnlyList<TimelineDto>> LoadTimelinesAsync(long heritageId, CancellationToken ct)
    {
        var timelines = await db.Timelines.AsNoTracking().Where(t => t.HeritageId == heritageId).ToListAsync(ct);
        var timelineIds = timelines.Select(t => t.Id).ToList();
        var events = await db.Events.AsNoTracking().Where(e => timelineIds.Contains(e.TimelineId)).ToListAsync(ct);
        var eventIds = events.Select(e => e.Id).ToList();
        var media = await db.Media.AsNoTracking().Where(m => m.EventId != null && eventIds.Contains(m.EventId.Value)).ToListAsync(ct);
        var mediaByEvent = media.ToLookup(m => m.EventId!.Value);
        var eventsByTimeline = events.ToLookup(e => e.TimelineId);
        return HeritageMapper.OrderTimelines(timelines)
            .Select(t => HeritageMapper.ToDto(t, eventsByTimeline[t.Id], mediaByEvent)).ToList();
    }

    private async Task<TimelineDto> LoadTimelineAsync(long timelineId, CancellationToken ct)
    {
        var heritageId = await db.Timelines.Where(t => t.Id == timelineId).Select(t => t.HeritageId).SingleAsync(ct);
        return (await LoadTimelinesAsync(heritageId, ct)).Single(t => t.Id == timelineId);
    }
}
