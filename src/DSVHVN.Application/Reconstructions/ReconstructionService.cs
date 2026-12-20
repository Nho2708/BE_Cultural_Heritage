using DSVHVN.Application.Audit;
using DSVHVN.Application.Common;
using DSVHVN.Application.Files;
using DSVHVN.Application.Models;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using static DSVHVN.Application.Reconstructions.EventVerificationService;

namespace DSVHVN.Application.Reconstructions;

/// <summary>
/// Hồ sơ dựng mô hình 3D của di sản (quản trị hệ thống), theo ba giai đoạn của quy trình dựng 3D.
/// <list type="bullet">
/// <item>Thu thập: gắn sự kiện của chính di sản (chỉ khi đang thu thập), thêm tư liệu (bản đồ, bản vẽ, ảnh, văn bản: tệp ảnh, PDF hoặc đường dẫn nguồn).
/// Sang giai đoạn dựng khi có ít nhất một sự kiện, mọi sự kiện có lần thẩm định mới nhất là "Đã xác nhận", và có ít nhất một tư liệu.</item>
/// <item>Dựng: các bước tạo sẵn theo cách dựng (sửa, thêm, xóa được), gắn kết quả — mô hình 3D bản nháp của cùng di sản: tệp .glb, hoặc mô hình Three.js với cách dựng từ khuôn mẫu.
/// Gửi duyệt khi mọi bước đã xong, có kết quả và các sự kiện vẫn được xác nhận.</item>
/// <item>Duyệt: xuất bản (hiện mô hình theo quy tắc một mô hình hiển thị mỗi di sản, ghi mô hình dựng từ hồ sơ nào) hoặc trả lại kèm lý do.
/// Người lập hồ sơ không tự duyệt hồ sơ của mình; người và thời điểm của quyết định gần nhất được ghi lại.
/// Hủy được khi chưa xuất bản; xóa (mềm) được khi chưa xuất bản.</item>
/// <item>Sự kiện căn cứ bị thẩm định lại khác "Đã xác nhận" sau khi hồ sơ đã qua thu thập: hồ sơ không tự gỡ, chỉ báo (<c>AttentionCount</c>, <c>NeedsAttention</c>).</item>
/// <item>Mọi thay đổi ghi nhật ký thao tác.</item>
/// </list>
/// </summary>
public sealed class ReconstructionService(
    IAppDbContext db, IAuditLogger audit, TimeProvider clock, IFileStorage storage, IImageProcessor images, HeritageModelService models)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Số sự kiện tối đa gắn một lần.</summary>
    private const int MaxEventsPerRequest = 50;

    // ---- Đọc ----

    public static IReadOnlyList<ReconstructionTemplateDto> Templates() =>
        HeritageModelRules.ThreeJsTemplates.Select(t => new ReconstructionTemplateDto(t.Key, t.Value)).ToList();

    public async Task<PagedResult<ReconstructionListItemDto>> ListAsync(Actor actor, ReconstructionListQuery query, CancellationToken ct)
    {
        EnsureAdmin(actor);
        var items = db.Reconstructions.AsNoTracking().Where(r => r.DeletedAt == null && r.Heritage!.DeletedAt == null);
        if (query.HeritageId is { } heritageId) items = items.Where(r => r.HeritageId == heritageId);
        if (query.Status is { } status) items = items.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            items = items.Where(r => r.Title.Contains(keyword) || (r.Heritage!.Name != null && r.Heritage.Name.Contains(keyword)));
        }

        var page = await items.OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.HeritageId, HeritageName = r.Heritage!.Name, HeritageSlug = r.Heritage.Slug, r.Title, r.TargetPeriod, r.Method, r.Status,
                ModelAlive = r.HeritageModel != null && r.HeritageModel.DeletedAt == null,
                EventIds = r.Events.Select(e => e.EventId).ToList(),
                MaterialCount = r.Materials.Count, StepCount = r.Steps.Count, StepsDone = r.Steps.Count(s => s.Status == StepStatus.DONE),
                r.CreatedAt, r.UpdatedAt, r.PublishedAt, r.ReviewedBy, ReviewerName = r.Reviewer == null ? null : r.Reviewer.FullName, r.ReviewedAt,
            })
            .ToPagedAsync(query.Page, query.PageSize, ct);

        var latest = await LatestAsync(db, page.Items.SelectMany(i => i.EventIds).Distinct().ToList(), ct);
        var rows = page.Items.Select(r => new ReconstructionListItemDto(
            r.Id, r.HeritageId, r.HeritageName, r.HeritageSlug, r.Title, r.TargetPeriod, r.Method, ReconstructionRules.Label(r.Method), r.Status,
            ReconstructionRules.Label(r.Status), r.EventIds.Count, r.MaterialCount, r.StepCount, r.StepsDone,
            r.ModelAlive,
            PastCollecting(r.Status) ? r.EventIds.Count(id => !IsConfirmed(latest, id)) : 0,
            r.CreatedAt, r.UpdatedAt, r.PublishedAt, r.ReviewedBy, r.ReviewerName, r.ReviewedAt)).ToList();
        return new PagedResult<ReconstructionListItemDto>(rows, page.Page, page.PageSize, page.TotalItems, page.TotalPages);
    }

    public async Task<ReconstructionDetailDto> GetAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureAdmin(actor);
        await FindAsync(id, "xem hồ sơ dựng 3D", ct);
        return await DetailAsync(actor, id, ct);
    }

    // ---- Lập, sửa, xóa ----

    public async Task<ReconstructionDetailDto> CreateAsync(Actor actor, CreateReconstructionRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        if (request.HeritageId is not { } heritageId) throw AppException.Validation("heritageId", Messages.Required("di sản"));
        var title = Text(request.Title, "title", "Tên hồ sơ", ReconstructionRules.TitleMaxLength, required: true, requiredLabel: "tên hồ sơ")!;
        var period = Text(request.TargetPeriod, "targetPeriod", "Thời điểm dựng", ReconstructionRules.TargetPeriodMaxLength, required: true,
            requiredLabel: "thời điểm dựng (ví dụ: Thời Lý, thế kỷ XI)")!;
        if (request.Method is not { } method) throw AppException.Validation("method", Messages.Required("cách dựng"));
        var note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength);

        var heritage = await db.Heritages.AsNoTracking().SingleOrDefaultAsync(h => h.Id == heritageId && h.DeletedAt == null, ct)
                       ?? throw AppException.Validation("heritageId", Messages.Invalid("Di sản", "không tồn tại"));
        var eventIds = await ValidateEventsAsync(heritage.Id, request.EventIds ?? [], ct);

        var item = new Reconstruction
        {
            HeritageId = heritage.Id,
            Title = title,
            TargetPeriod = period,
            Method = method,
            Status = ReconstructionStatus.COLLECTING,
            Note = note,
            CreatedBy = actor.UserId,
            CreatedAt = Now,
            Events = eventIds.Select(e => new ReconstructionEvent { EventId = e }).ToList(),
            Steps = ReconstructionRules.DefaultSteps(method)
                .Select((name, i) => new ReconstructionStep { SortOrder = i + 1, Name = name, Status = StepStatus.TODO }).ToList(),
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Reconstructions.Add(item);
        await db.SaveChangesAsync(ct);
        Record(AuditAction.RECONSTRUCTION_CREATED, item, actor, "created", new { method, events = eventIds });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await DetailAsync(actor, item.Id, ct);
    }

    /// <summary>Sửa tên, thời điểm dựng, ghi chú. Hồ sơ đã hủy chỉ xem.</summary>
    public async Task<ReconstructionDetailDto> UpdateAsync(Actor actor, long id, UpdateReconstructionRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "sửa hồ sơ dựng 3D";
        var item = await FindAsync(id, action, ct);
        if (item.Status == ReconstructionStatus.CANCELLED) throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ đã hủy chỉ xem được."));
        item.Title = Text(request.Title, "title", "Tên hồ sơ", ReconstructionRules.TitleMaxLength, required: true, requiredLabel: "tên hồ sơ")!;
        item.TargetPeriod = Text(request.TargetPeriod, "targetPeriod", "Thời điểm dựng", ReconstructionRules.TargetPeriodMaxLength, required: true,
            requiredLabel: "thời điểm dựng (ví dụ: Thời Lý, thế kỷ XI)")!;
        item.Note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength);
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "updated");
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>Xóa mềm hồ sơ chưa xuất bản. Sự kiện được giải phóng (xóa được), mô hình bản nháp và tư liệu trong kho được giữ.</summary>
    public async Task DeleteAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "xóa hồ sơ dựng 3D";
        var item = await FindAsync(id, action, ct);
        if (item.Status == ReconstructionStatus.PUBLISHED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ đã xuất bản là nguồn gốc của mô hình đang dùng nên được giữ lại."));
        item.DeletedAt = Now;
        Record(AuditAction.RECONSTRUCTION_DELETED, item, actor, "deleted");
        await db.SaveChangesAsync(ct);
    }

    // ---- Sự kiện căn cứ ----

    /// <summary>Gắn thêm sự kiện của chính di sản (bỏ qua sự kiện đã gắn). Chỉ khi hồ sơ đang thu thập.</summary>
    public async Task<ReconstructionDetailDto> LinkEventsAsync(Actor actor, long id, LinkEventsRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "gắn sự kiện vào hồ sơ";
        var item = await FindAsync(id, action, ct, withEvents: true);
        if (item.Status != ReconstructionStatus.COLLECTING)
            throw AppException.BusinessRule(Messages.Blocked(action,
                "Chỉ gắn sự kiện khi hồ sơ đang thu thập tư liệu. Hãy lập hồ sơ mới nếu cần căn cứ khác."));
        if ((request.EventIds ?? []).Count == 0) throw AppException.Validation("eventIds", Messages.Required("ít nhất một sự kiện"));
        var ids = await ValidateEventsAsync(item.HeritageId, request.EventIds!, ct);
        var added = ids.Where(e => item.Events.All(x => x.EventId != e)).ToList();
        foreach (var e in added) item.Events.Add(new ReconstructionEvent { ReconstructionId = id, EventId = e });
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "events-linked", new { events = added });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>Gỡ sự kiện khỏi hồ sơ: khi đang thu thập, hoặc đang dựng mà vẫn còn ít nhất một sự kiện.</summary>
    public async Task<ReconstructionDetailDto> UnlinkEventAsync(Actor actor, long id, long eventId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "gỡ sự kiện khỏi hồ sơ";
        var item = await FindAsync(id, action, ct, withEvents: true);
        EnsureOpen(item, action);
        var link = item.Events.SingleOrDefault(e => e.EventId == eventId)
                   ?? throw AppException.NotFound(Messages.NotFound(action, "sự kiện trong hồ sơ"));
        if (item.Status == ReconstructionStatus.MODELING && item.Events.Count <= 1)
            throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ đang dựng phải còn ít nhất một sự kiện làm căn cứ."));
        db.ReconstructionEvents.Remove(link);
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "event-unlinked", new { eventId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    // ---- Tư liệu ----

    /// <summary>Thêm tư liệu bằng đường dẫn nguồn (http, https). Khi đang thu thập hoặc đang dựng.</summary>
    public async Task<ReconstructionDetailDto> AddMaterialAsync(Actor actor, long id, MaterialRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "thêm tư liệu";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var material = BuildMaterial(request, sourceRequired: true);
        material.ReconstructionId = id;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ReconstructionMaterials.Add(material);
        Touch(item);
        await db.SaveChangesAsync(ct);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "material-added", new { materialId = material.Id, material.MaterialType });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>
    /// Thêm tư liệu kèm tệp: ảnh JPG, PNG, WEBP tối đa 5 MB (bỏ EXIF, có ảnh thu nhỏ) hoặc PDF tối đa 10 MB; nhận dạng bằng nội dung tệp, không tin đuôi tệp.
    /// Đường dẫn nguồn tùy chọn.
    /// </summary>
    public async Task<ReconstructionDetailDto> UploadMaterialAsync(Actor actor, long id, MaterialRequest request, UploadedFile? file, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "thêm tư liệu";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var material = BuildMaterial(request, sourceRequired: false);
        material.ReconstructionId = id;
        if (file is null || file.Content.Length == 0) throw AppException.Validation("file", Messages.Required("tệp tư liệu"));

        var fileId = Guid.NewGuid();
        var saved = new List<string>();
        try
        {
            if (ReconstructionRules.IsPdf(file.Content))
            {
                if (file.Content.Length > ReconstructionRules.MaxPdfBytes)
                    throw AppException.Validation("file", Messages.Invalid("Tệp PDF", "tối đa 10 MB"));
                var key = StoredFileRules.DocumentKey(fileId);
                saved.Add(key);
                await storage.SaveAsync(key, file.Content, ct);
                material.FileUrl = storage.PublicUrl(key);
            }
            else
            {
                var image = UploadedImages.Process(file, images.Process);
                var key = StoredFileRules.ImageKey(fileId, image.Extension);
                var thumb = StoredFileRules.ThumbnailKey(fileId);
                saved.Add(key);
                await storage.SaveAsync(key, image.Content, ct);
                saved.Add(thumb);
                await storage.SaveAsync(thumb, image.Thumbnail, ct);
                material.FileUrl = storage.PublicUrl(key);
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.ReconstructionMaterials.Add(material);
            Touch(item);
            await db.SaveChangesAsync(ct);
            Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "material-uploaded",
                new { materialId = material.Id, material.MaterialType, sizeBytes = file.Content.Length });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            foreach (var key in saved)
            {
                try { await storage.DeleteAsync(key, CancellationToken.None); }
                catch (Exception) { /* Tệp thừa không được làm mất lỗi gốc. */ }
            }
            throw;
        }
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>Gỡ tư liệu (tệp vẫn giữ trong kho). Hồ sơ đang dựng phải còn ít nhất một tư liệu.</summary>
    public async Task<ReconstructionDetailDto> RemoveMaterialAsync(Actor actor, long id, long materialId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "gỡ tư liệu";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var material = await db.ReconstructionMaterials.SingleOrDefaultAsync(m => m.Id == materialId && m.ReconstructionId == id, ct)
                       ?? throw AppException.NotFound(Messages.NotFound(action, "tư liệu"));
        if (item.Status == ReconstructionStatus.MODELING && await db.ReconstructionMaterials.CountAsync(m => m.ReconstructionId == id, ct) <= 1)
            throw AppException.BusinessRule(Messages.Blocked(action, "Hồ sơ đang dựng phải còn ít nhất một tư liệu."));
        db.ReconstructionMaterials.Remove(material);
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "material-removed", new { materialId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    // ---- Bước dựng ----

    public async Task<ReconstructionDetailDto> AddStepAsync(Actor actor, long id, AddStepRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "thêm bước dựng";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var name = Text(request.Name, "name", "Tên bước", ReconstructionRules.StepNameMaxLength, required: true, requiredLabel: "tên bước")!;
        var note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength);
        var orders = await db.ReconstructionSteps.Where(s => s.ReconstructionId == id).Select(s => s.SortOrder).ToListAsync(ct);
        if (orders.Count >= ReconstructionRules.MaxSteps)
            throw AppException.BusinessRule(Messages.Blocked(action, $"Một hồ sơ có tối đa {ReconstructionRules.MaxSteps} bước."));
        var step = new ReconstructionStep
        {
            ReconstructionId = id, SortOrder = (orders.Count == 0 ? 0 : orders.Max()) + 1, Name = name, Note = note, Status = StepStatus.TODO,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ReconstructionSteps.Add(step);
        Touch(item);
        await db.SaveChangesAsync(ct);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "step-added", new { stepId = step.Id, name });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>Sửa bước (thay cả). Trạng thái chỉ đổi khi hồ sơ đang dựng; bước đã xong ghi thời điểm xong.</summary>
    public async Task<ReconstructionDetailDto> UpdateStepAsync(Actor actor, long id, long stepId, UpdateStepRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "sửa bước dựng";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var step = await db.ReconstructionSteps.SingleOrDefaultAsync(s => s.Id == stepId && s.ReconstructionId == id, ct)
                   ?? throw AppException.NotFound(Messages.NotFound(action, "bước dựng"));
        var name = Text(request.Name, "name", "Tên bước", ReconstructionRules.StepNameMaxLength, required: true, requiredLabel: "tên bước")!;
        var note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength);
        var image = Text(request.ResultImageUrl, "resultImageUrl", "Ảnh kết quả", ReconstructionRules.UrlMaxLength);
        if (image is not null && !ValidationRules.IsHttpUrl(image) && !StoredFileRules.IsStoredPath(image))
            throw AppException.Validation("resultImageUrl", Messages.Invalid("Ảnh kết quả", "phải là đường dẫn http, https hoặc ảnh đã tải lên"));
        var status = request.Status ?? step.Status;
        if (status != step.Status && item.Status != ReconstructionStatus.MODELING)
            throw AppException.BusinessRule(Messages.Blocked(action, "Chỉ đổi trạng thái bước khi hồ sơ đang ở giai đoạn dựng."));

        var before = step.Status;
        step.Name = name;
        step.Note = note;
        step.ResultImageUrl = image;
        if (status != step.Status)
        {
            step.Status = status;
            step.CompletedAt = status == StepStatus.DONE ? Now : null;
        }
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "step-updated", new { stepId, from = before, to = status });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    public async Task<ReconstructionDetailDto> RemoveStepAsync(Actor actor, long id, long stepId, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "xóa bước dựng";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        var step = await db.ReconstructionSteps.SingleOrDefaultAsync(s => s.Id == stepId && s.ReconstructionId == id, ct)
                   ?? throw AppException.NotFound(Messages.NotFound(action, "bước dựng"));
        db.ReconstructionSteps.Remove(step);
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "step-removed", new { stepId, step.Name });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    // ---- Kết quả ----

    /// <summary>
    /// Gắn mô hình 3D có sẵn làm kết quả: mô hình của cùng di sản, đúng định dạng của cách dựng (Three.js với khuôn mẫu, <c>.glb</c> với hai cách còn lại), chưa gỡ,
    /// chưa hiển thị, chưa là kết quả của hồ sơ khác. <c>HeritageModelId</c> null là gỡ kết quả.
    /// </summary>
    public async Task<ReconstructionDetailDto> AttachModelAsync(Actor actor, long id, AttachModelRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "gắn mô hình 3D vào hồ sơ";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);

        if (request.HeritageModelId is { } modelId)
        {
            var model = await db.HeritageModels.AsNoTracking().SingleOrDefaultAsync(m => m.Id == modelId && m.DeletedAt == null, ct);
            if (model is null || model.HeritageId != item.HeritageId)
                throw AppException.Validation("heritageModelId", Messages.Invalid("Mô hình 3D", "chỉ chọn mô hình 3D chưa gỡ của chính di sản này"));
            if (model.FileFormat != ReconstructionRules.ResultFormat(item.Method))
                throw AppException.Validation("heritageModelId", Messages.Invalid("Mô hình 3D", item.Method == ReconstructionMethod.FROM_TEMPLATE
                    ? "hồ sơ dựng từ khuôn mẫu chỉ nhận mô hình Three.js" : "cách dựng này chỉ nhận mô hình từ tệp .glb"));
            if (model.Status == ContentStatus.PUBLISHED)
                throw AppException.Validation("heritageModelId", Messages.Invalid("Mô hình 3D",
                    "mô hình đang hiển thị, hãy chọn bản nháp (mô hình chỉ hiện khi hồ sơ được xuất bản)"));
            var taken = model.ReconstructionId is not null || await db.Reconstructions.AnyAsync(r => r.Id != id && r.HeritageModelId == modelId
                && r.DeletedAt == null && r.Status != ReconstructionStatus.CANCELLED, ct);
            if (taken)
                throw AppException.Validation("heritageModelId", Messages.Invalid("Mô hình 3D", "mô hình đã là kết quả của một hồ sơ khác"));
        }

        item.HeritageModelId = request.HeritageModelId;
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, request.HeritageModelId is null ? "model-detached" : "model-attached",
            new { heritageModelId = request.HeritageModelId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    /// <summary>
    /// Lưu kết quả của cách dựng từ khuôn mẫu: tạo mô hình Three.js bản nháp của di sản rồi gắn vào hồ sơ, hoặc sửa mô hình đang gắn (giữ ảnh xem trước, thứ tự).
    /// Cấu hình và ghi công kiểm theo đúng quy tắc của tab Mô hình 3D; tên để trống thì lấy tên hồ sơ.
    /// </summary>
    public async Task<ReconstructionDetailDto> SetTemplateAsync(Actor actor, long id, TemplateRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "chọn khuôn mẫu";
        var item = await FindAsync(id, action, ct);
        EnsureOpen(item, action);
        if (item.Method != ReconstructionMethod.FROM_TEMPLATE)
            throw AppException.BusinessRule(Messages.Blocked(action, "Chỉ hồ sơ dựng từ khuôn mẫu kiến trúc mới chọn khuôn mẫu."));
        if (string.IsNullOrWhiteSpace(request.SceneConfigJson))
            throw AppException.Validation("sceneConfigJson", Messages.Required("cấu hình JSON của mô hình Three.js"));
        var title = ValidationRules.TrimToNull(request.Title) ?? item.Title;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = item.HeritageModelId is { } currentId
            ? await db.HeritageModels.AsNoTracking().SingleOrDefaultAsync(m => m.Id == currentId && m.DeletedAt == null
                && m.FileFormat == ModelFormat.THREEJS && m.Status != ContentStatus.PUBLISHED, ct)
            : null;
        if (current is null)
        {
            var created = await models.CreateAsync(actor, item.HeritageId, new HeritageModelRequest(title, null, null, request.Author, request.License,
                request.LicenseUrl, request.SourceUrl, null, false, ModelFormat.THREEJS, request.SceneConfigJson), ct);
            item.HeritageModelId = created.Id;
        }
        else
        {
            await models.UpdateAsync(actor, current.Id, new UpdateHeritageModelRequest(title, null, current.PosterUrl, request.Author, request.License,
                request.LicenseUrl, request.SourceUrl, null, ModelFormat.THREEJS, request.SceneConfigJson), ct);
        }
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_UPDATED, item, actor, "template-set",
            new { heritageModelId = item.HeritageModelId, template = HeritageModelRules.ExtractThreeJsTemplate(request.SceneConfigJson) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await DetailAsync(actor, id, ct);
    }

    // ---- Chuyển giai đoạn ----

    public async Task<ReconstructionDetailDto> StartModelingAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "chuyển hồ sơ sang giai đoạn dựng";
        var item = await FindAsync(id, action, ct);
        EnsureStatus(item, ReconstructionStatus.COLLECTING, action, "Hồ sơ không còn ở giai đoạn thu thập tư liệu.");
        var readiness = await ReadinessAsync(item, ct);
        if (readiness.StartModeling.Count > 0) throw AppException.BusinessRule(Messages.Blocked(action, string.Join(" ", readiness.StartModeling)));
        return await ChangeStatusAsync(actor, item, ReconstructionStatus.MODELING, null, ct);
    }

    public async Task<ReconstructionDetailDto> SubmitAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "gửi duyệt hồ sơ";
        var item = await FindAsync(id, action, ct);
        EnsureStatus(item, ReconstructionStatus.MODELING, action, "Chỉ gửi duyệt hồ sơ đang ở giai đoạn dựng.");
        var readiness = await ReadinessAsync(item, ct);
        if (readiness.SubmitForReview.Count > 0) throw AppException.BusinessRule(Messages.Blocked(action, string.Join(" ", readiness.SubmitForReview)));
        return await ChangeStatusAsync(actor, item, ReconstructionStatus.REVIEWING, null, ct);
    }

    /// <summary>Trả hồ sơ chờ duyệt về giai đoạn dựng; bắt buộc ghi lý do, người lập hồ sơ không tự làm được. Ghi người và thời điểm quyết định.</summary>
    public async Task<ReconstructionDetailDto> ReturnAsync(Actor actor, long id, TransitionRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "trả lại hồ sơ";
        var item = await FindAsync(id, action, ct);
        EnsureStatus(item, ReconstructionStatus.REVIEWING, action, "Chỉ trả lại hồ sơ đang chờ duyệt.");
        EnsureReviewer(item, actor);
        var note = Text(request.Note, "note", "Lý do trả lại", ReconstructionRules.NoteMaxLength, required: true, requiredLabel: "lý do trả lại")!;
        MarkReviewed(item, actor);
        return await ChangeStatusAsync(actor, item, ReconstructionStatus.MODELING, note, ct);
    }

    public async Task<ReconstructionDetailDto> CancelAsync(Actor actor, long id, TransitionRequest request, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "hủy hồ sơ";
        var item = await FindAsync(id, action, ct);
        if (item.Status is ReconstructionStatus.PUBLISHED or ReconstructionStatus.CANCELLED)
            throw AppException.BusinessRule(Messages.Blocked(action, item.Status == ReconstructionStatus.PUBLISHED
                ? "Hồ sơ đã xuất bản. Muốn thôi hiện mô hình, hãy ẩn mô hình ở tab Mô hình 3D." : "Hồ sơ đã hủy."));
        var note = Text(request.Note, "note", "Lý do hủy", ReconstructionRules.NoteMaxLength);
        return await ChangeStatusAsync(actor, item, ReconstructionStatus.CANCELLED, note, ct);
    }

    /// <summary>
    /// Xuất bản hồ sơ chờ duyệt: hiện mô hình kết quả theo quy tắc mô hình hiện có (mỗi di sản một mô hình hiển thị), ghi mô hình dựng từ hồ sơ này và người duyệt.
    /// Người lập hồ sơ không tự xuất bản được.
    /// </summary>
    public async Task<ReconstructionDetailDto> PublishAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureAdmin(actor);
        const string action = "xuất bản hồ sơ";
        var item = await FindAsync(id, action, ct);
        EnsureStatus(item, ReconstructionStatus.REVIEWING, action, "Chỉ xuất bản hồ sơ đang chờ duyệt.");
        EnsureReviewer(item, actor);
        var readiness = await ReadinessAsync(item, ct);
        if (readiness.Publish.Count > 0) throw AppException.BusinessRule(Messages.Blocked(action, string.Join(" ", readiness.Publish)));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var modelId = item.HeritageModelId!.Value;
        await models.ShowAsync(actor, modelId, viaReconstruction: true, ct);
        var model = await db.HeritageModels.SingleAsync(m => m.Id == modelId, ct);
        model.ReconstructionId = item.Id;
        MarkReviewed(item, actor);
        item.PublishedAt = item.ReviewedAt;
        var result = await ChangeStatusAsync(actor, item, ReconstructionStatus.PUBLISHED, null, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    // ---- Nội bộ ----

    private async Task<ReconstructionDetailDto> ChangeStatusAsync(Actor actor, Reconstruction item, ReconstructionStatus to, string? note, CancellationToken ct)
    {
        var from = item.Status;
        item.Status = to;
        if (note is not null || to is ReconstructionStatus.CANCELLED || (from, to) == (ReconstructionStatus.COLLECTING, ReconstructionStatus.MODELING))
            item.StatusNote = note;
        Touch(item);
        Record(AuditAction.RECONSTRUCTION_STATUS_CHANGED, item, actor, "status-changed",
            new { from, to, note, heritageModelId = item.HeritageModelId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(actor, item.Id, ct);
    }

    /// <summary>Lý do còn thiếu của từng bước chuyển (câu tiếng Việt, rỗng là chuyển được).</summary>
    private async Task<ReconstructionReadinessDto> ReadinessAsync(Reconstruction item, CancellationToken ct)
    {
        var eventIds = await db.ReconstructionEvents.AsNoTracking().Where(e => e.ReconstructionId == item.Id).Select(e => e.EventId).ToListAsync(ct);
        var latest = await LatestAsync(db, eventIds, ct);
        var materials = await db.ReconstructionMaterials.CountAsync(m => m.ReconstructionId == item.Id, ct);
        var steps = await db.ReconstructionSteps.AsNoTracking().Where(s => s.ReconstructionId == item.Id).Select(s => s.Status).ToListAsync(ct);
        var unconfirmed = eventIds.Count(e => !IsConfirmed(latest, e));

        var basis = new List<string>();
        if (eventIds.Count == 0) basis.Add("Hồ sơ cần ít nhất một sự kiện làm căn cứ.");
        if (unconfirmed > 0) basis.Add($"Còn {unconfirmed} sự kiện chưa được thẩm định xác nhận (lần thẩm định mới nhất phải là \"Đã xác nhận\").");
        var start = new List<string>(basis);
        if (materials == 0) start.Add("Hồ sơ cần ít nhất một tư liệu.");

        var result = await ResultProblemsAsync(item, ct);
        var submit = new List<string>(basis);
        if (steps.Count == 0) submit.Add("Hồ sơ cần ít nhất một bước dựng.");
        else if (steps.Any(s => s != StepStatus.DONE)) submit.Add($"Còn {steps.Count(s => s != StepStatus.DONE)} bước dựng chưa xong.");
        submit.AddRange(result);

        var publish = new List<string>(basis);
        publish.AddRange(result);
        if (item.HeritageModelId is { } modelId
            && await db.HeritageModels.AnyAsync(m => m.HeritageId == item.HeritageId && m.Id != modelId && m.DeletedAt == null
                && m.Status == ContentStatus.PUBLISHED, ct))
            publish.Add("Di sản đã có một mô hình 3D đang hiển thị, hãy ẩn mô hình đó ở tab Mô hình 3D trước.");

        return new ReconstructionReadinessDto(start, submit, publish);
    }

    private async Task<IReadOnlyList<string>> ResultProblemsAsync(Reconstruction item, CancellationToken ct)
    {
        if (item.HeritageModelId is not { } modelId)
            return [item.Method == ReconstructionMethod.FROM_TEMPLATE ? "Hãy chọn khuôn mẫu kiến trúc làm kết quả." : "Hãy gắn mô hình 3D (bản nháp) làm kết quả."];
        var alive = await db.HeritageModels.AnyAsync(m => m.Id == modelId && m.DeletedAt == null && m.HeritageId == item.HeritageId, ct);
        return alive ? [] : ["Mô hình 3D kết quả đã bị gỡ, hãy gắn mô hình khác."];
    }

    private async Task<ReconstructionDetailDto> DetailAsync(Actor actor, long id, CancellationToken ct)
    {
        var item = await db.Reconstructions.AsNoTracking()
            .Include(r => r.Heritage).Include(r => r.Creator).Include(r => r.Reviewer).Include(r => r.HeritageModel)
            .Include(r => r.Events).ThenInclude(e => e.Event!).ThenInclude(e => e.Timeline)
            .Include(r => r.Materials).Include(r => r.Steps)
            .SingleAsync(r => r.Id == id, ct);
        var latest = await LatestAsync(db, item.Events.Select(e => e.EventId).ToList(), ct);
        var past = PastCollecting(item.Status);

        var events = item.Events.Select(x => x.Event!)
            .OrderBy(e => e.StartYear).ThenBy(e => e.StartMonth ?? 0).ThenBy(e => e.StartDay ?? 0).ThenBy(e => e.Id)
            .Select(e =>
            {
                var confirmed = IsConfirmed(latest, e.Id);
                return new ReconstructionEventDto(e.Id, e.Name, e.TimelineId, e.Timeline?.Name, e.StartYear, TimeText(e), latest.GetValueOrDefault(e.Id),
                    confirmed, past && !confirmed);
            }).ToList();
        var materials = item.Materials.OrderBy(m => m.Id).Select(m => new ReconstructionMaterialDto(
            m.Id, m.MaterialType, ReconstructionRules.Label(m.MaterialType), m.Title, m.FileUrl, StoredFileRules.ThumbnailUrlOf(m.FileUrl),
            m.FileUrl is not null && m.FileUrl.EndsWith("." + StoredFileRules.Pdf, StringComparison.OrdinalIgnoreCase),
            m.SourceUrl, m.SourceName, m.LicenseName, m.Note, m.CreatedAt)).ToList();
        var steps = item.Steps.OrderBy(s => s.SortOrder).Select(s => new ReconstructionStepDto(
            s.Id, s.SortOrder, s.Name, s.Status, ReconstructionRules.Label(s.Status), s.ResultImageUrl, s.Note, s.CompletedAt)).ToList();
        var model = item.HeritageModel is { DeletedAt: null } attached ? HeritageModelService.ToDto(attached, item.Heritage!.Status,
            item.Status == ReconstructionStatus.CANCELLED ? null : new ModelDossierDto(item.Id, item.Title, item.Status)) : null;

        return new ReconstructionDetailDto(
            item.Id, item.HeritageId, item.Heritage!.Name, item.Heritage.Slug, item.Title, item.TargetPeriod, item.Method, ReconstructionRules.Label(item.Method),
            item.Status, ReconstructionRules.Label(item.Status), item.Note, item.StatusNote, model,
            item.CreatedBy, item.Creator?.FullName, item.CreatedAt, item.UpdatedAt, item.PublishedAt,
            item.ReviewedBy, item.Reviewer?.FullName, item.ReviewedAt, CanReview(item, actor),
            events.Count(e => e.NeedsAttention), events, materials, steps, await ReadinessAsync(item, ct));
    }

    private async Task<Reconstruction> FindAsync(long id, string action, CancellationToken ct, bool withEvents = false)
    {
        IQueryable<Reconstruction> query = db.Reconstructions;
        if (withEvents) query = query.Include(r => r.Events);
        return await query.SingleOrDefaultAsync(r => r.Id == id && r.DeletedAt == null && r.Heritage!.DeletedAt == null, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "hồ sơ dựng 3D"));
    }

    /// <summary>Sự kiện phải là sự kiện của dòng thời gian của chính di sản; trả id không lặp theo thứ tự gửi.</summary>
    private async Task<IReadOnlyList<long>> ValidateEventsAsync(long heritageId, IReadOnlyList<long> eventIds, CancellationToken ct)
    {
        if (eventIds.Count == 0) return [];
        var ids = eventIds.Distinct().ToList();
        if (ids.Count > MaxEventsPerRequest)
            throw AppException.Validation("eventIds", Messages.Invalid("Sự kiện", $"tối đa {MaxEventsPerRequest} sự kiện một lần"));
        var found = await db.Events.AsNoTracking().CountAsync(e => ids.Contains(e.Id) && e.Timeline!.HeritageId == heritageId, ct);
        if (found != ids.Count)
            throw AppException.Validation("eventIds", Messages.Invalid("Sự kiện", "chỉ chọn sự kiện thuộc dòng thời gian của chính di sản này"));
        return ids;
    }

    private static ReconstructionMaterial BuildMaterial(MaterialRequest request, bool sourceRequired)
    {
        if (request.MaterialType is not { } type) throw AppException.Validation("materialType", Messages.Required("loại tư liệu"));
        var title = Text(request.Title, "title", "Tên tư liệu", ReconstructionRules.TitleMaxLength, required: true, requiredLabel: "tên tư liệu")!;
        var source = Text(request.SourceUrl, "sourceUrl", "Đường dẫn nguồn", ReconstructionRules.UrlMaxLength, required: sourceRequired,
            requiredLabel: "đường dẫn nguồn (hoặc tải tệp tư liệu lên)");
        if (source is not null && !ValidationRules.IsHttpUrl(source))
            throw AppException.Validation("sourceUrl", Messages.Invalid("Đường dẫn nguồn", "phải bắt đầu bằng http:// hoặc https://"));
        return new ReconstructionMaterial
        {
            MaterialType = type,
            Title = title,
            SourceUrl = source,
            SourceName = Text(request.SourceName, "sourceName", "Tên nguồn", ReconstructionRules.SourceNameMaxLength),
            LicenseName = Text(request.LicenseName, "licenseName", "Giấy phép", ReconstructionRules.LicenseNameMaxLength),
            Note = Text(request.Note, "note", "Ghi chú", ReconstructionRules.NoteMaxLength),
        };
    }

    private static bool IsConfirmed(IReadOnlyDictionary<long, VerificationSummaryDto> latest, long eventId) =>
        latest.TryGetValue(eventId, out var v) && v.Result == VerificationResult.CONFIRMED;

    private static bool PastCollecting(ReconstructionStatus status) =>
        status is ReconstructionStatus.MODELING or ReconstructionStatus.REVIEWING or ReconstructionStatus.PUBLISHED;

    private static void EnsureAdmin(Actor actor)
    {
        if (actor.Role != RoleCode.ADMIN) throw AppException.Forbidden(Messages.Forbidden);
    }

    private static void EnsureOpen(Reconstruction item, string action)
    {
        if (!ReconstructionRules.IsOpen(item.Status))
            throw AppException.BusinessRule(Messages.Blocked(action,
                $"Hồ sơ đang ở giai đoạn \"{ReconstructionRules.Label(item.Status)}\"; chỉ sửa được khi đang thu thập tư liệu hoặc đang dựng."));
    }

    private static void EnsureStatus(Reconstruction item, ReconstructionStatus expected, string action, string reason)
    {
        if (item.Status != expected) throw AppException.BusinessRule(Messages.Blocked(action, reason));
    }

    /// <summary>Người được duyệt (xuất bản, trả lại) hồ sơ: quản trị hệ thống khác người lập.</summary>
    private static bool CanReview(Reconstruction item, Actor actor) => item.CreatedBy != actor.UserId;

    private static void EnsureReviewer(Reconstruction item, Actor actor)
    {
        if (!CanReview(item, actor))
            throw AppException.BusinessRule(new AppMessage(MessageCodes.Blocked,
                "Người lập hồ sơ không được tự duyệt. Cần một quản trị hệ thống khác duyệt."));
    }

    private void MarkReviewed(Reconstruction item, Actor actor)
    {
        item.ReviewedBy = actor.UserId;
        item.ReviewedAt = Now;
    }

    private void Touch(Reconstruction item) => item.UpdatedAt = Now;

    private void Record(AuditAction action, Reconstruction item, Actor actor, string change, object? details = null) =>
        audit.Record(action, AuditTargets.Reconstructions, item.Id == 0 ? null : item.Id, actor, newValue: new
        {
            change,
            heritageId = item.HeritageId,
            status = item.Status,
            details,
        });
}
