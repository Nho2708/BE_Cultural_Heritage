using DSVHVN.Application.Common;
using DSVHVN.Application.Files;
using DSVHVN.Application.Reconstructions;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Identity;
using DSVHVN.Domain.Resources;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Resources;

/// <summary>
/// Thư viện học liệu của trường (giáo viên): chọn nguồn từ di sản đã xuất bản (ảnh, âm thanh, video của di sản và các sự kiện; mô hình 3D đang xuất bản),
/// tạo học liệu từ nguồn hoặc từ tệp tải lên, sửa, xóa.
/// <list type="bullet">
/// <item>Giáo viên thấy và gắn được học liệu của trường mình và học liệu chung; học liệu của trường khác như không tồn tại.</item>
/// <item>Chỉ người tạo sửa, xóa. Học liệu đang nằm trong câu hỏi của bài kiểm tra thì không sửa được (học sinh đã hoặc sẽ làm bài với đúng học liệu đó).</item>
/// <item>Xóa là xóa mềm: học liệu biến khỏi thư viện, không gắn mới được, nhưng câu hỏi và phần bài học đã gắn vẫn hiện học liệu cho học sinh
/// (bài làm, kết quả không bị hỏng).</item>
/// <item>Tải lên: ảnh như ảnh của thư viện di sản (JPG, PNG, WEBP, tối đa 5 MB, bỏ EXIF, có ảnh thu nhỏ); âm thanh MP3, M4A, OGG tối đa 10 MB;
/// video MP4, WEBM tối đa 30 MB; nhận dạng bằng nội dung tệp. Mô hình 3D không tải lên được, chỉ lấy từ mô hình 3D đã xuất bản của di sản.</item>
/// </list>
/// </summary>
public sealed class LearningResourceService(IAppDbContext db, IFileStorage storage, IImageProcessor images, TimeProvider clock)
{
    // ---- Nguồn của di sản ----

    /// <summary>Ảnh, âm thanh, video (của di sản và các sự kiện trên dòng thời gian) và mô hình 3D đang xuất bản của một di sản đã xuất bản.</summary>
    public async Task<ResourceSourcesDto> SourcesAsync(Actor actor, long heritageId, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var heritage = await db.Heritages.AsNoTracking()
            .Where(h => h.Id == heritageId && h.DeletedAt == null && h.Status == ContentStatus.PUBLISHED)
            .Select(h => new { h.Id, h.Name }).SingleOrDefaultAsync(ct)
            ?? throw AppException.NotFound(Messages.NotFound("xem nguồn học liệu", "di sản đã xuất bản"));

        var own = await db.Media.AsNoTracking().Where(m => m.HeritageId == heritageId)
            .OrderBy(m => m.SortOrder ?? int.MaxValue).ThenBy(m => m.Id)
            .Select(m => new { Media = m, EventName = (string?)null }).ToListAsync(ct);
        var shownEvents = db.Events.Where(EventVisibility.Shown);   // sự kiện bị thẩm định "Không xác nhận" không làm nguồn cho học liệu mới
        var onEvents = await db.Media.AsNoTracking()
            .Where(m => m.EventId != null && m.Event!.Timeline!.HeritageId == heritageId && shownEvents.Any(e => e.Id == m.EventId))
            .OrderBy(m => m.Event!.StartYear).ThenBy(m => m.EventId).ThenBy(m => m.SortOrder ?? int.MaxValue).ThenBy(m => m.Id)
            .Select(m => new { Media = m, EventName = m.Event!.Name }).ToListAsync(ct);

        var items = own.Concat(onEvents)
            .Select(x => (Type: LearningResourceRules.FromMediaType(x.Media.MediaType), x.Media, x.EventName))
            .Where(x => x.Type is not null && !string.IsNullOrEmpty(x.Media.Url))
            .Select(x => new ResourceMediaSourceDto(x.Media.Id, x.Type!.Value, x.Media.Url,
                x.Type == LearningResourceType.IMAGE ? StoredFileRules.ThumbnailUrlOf(x.Media.Url) ?? x.Media.Url : null,
                x.Media.Caption, x.Media.Credit, x.Media.EventId, x.EventName, LearningResourceRules.IsEmbedPage(x.Type.Value, x.Media.Url)))
            .ToList();

        var model = await db.HeritageModels.AsNoTracking()
            .Where(m => m.HeritageId == heritageId && m.DeletedAt == null && m.Status == ContentStatus.PUBLISHED)
            .OrderBy(m => m.Id)
            .Select(m => new ResourceModelSourceDto(m.Id, m.Title, m.FileUrl, m.FileSizeBytes, m.PosterUrl, m.Credit, m.FileFormat, m.SceneConfigJson))
            .FirstOrDefaultAsync(ct);

        return new ResourceSourcesDto(heritage.Id, heritage.Name,
            items.Where(i => i.Type == LearningResourceType.IMAGE).ToList(),
            items.Where(i => i.Type == LearningResourceType.AUDIO).ToList(),
            items.Where(i => i.Type == LearningResourceType.VIDEO).ToList(),
            model);
    }

    // ---- Thư viện học liệu ----

    /// <summary>Học liệu chưa xóa của trường và học liệu chung, mới tạo trước; lọc theo di sản của nguồn, loại, của tôi, từ khóa trong tiêu đề.</summary>
    public async Task<ResourcePageDto> ListAsync(Actor actor, ResourceListQuery query, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var organizationId = actor.RequireOrganizationId();
        var resources = Visible(organizationId).Where(r => r.DeletedAt == null);
        if (query.Type is { } type) resources = resources.Where(r => r.ResourceType == type);
        if (query.Mine == true) resources = resources.Where(r => r.CreatedBy == actor.UserId);
        if (query.HeritageId is { } heritageId)
            resources = resources.Where(r => (r.Media != null && (r.Media.HeritageId == heritageId || r.Media.Event!.Timeline!.HeritageId == heritageId))
                                             || (r.HeritageModel != null && r.HeritageModel.HeritageId == heritageId));
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            resources = resources.Where(r => r.Title.Contains(keyword));
        }

        var page = await resources.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => r.Id)
            .ToPagedAsync(query.Page, query.PageSize, ct);
        var items = await DtosAsync(actor, page.Items, ct);
        return new ResourcePageDto(items, page.Page, page.PageSize, page.TotalItems, page.TotalPages);
    }

    public async Task<LearningResourceDto> GetAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var organizationId = actor.RequireOrganizationId();
        if (!await Visible(organizationId).AnyAsync(r => r.Id == id && r.DeletedAt == null, ct))
            throw AppException.NotFound(Messages.NotFound("xem học liệu", "học liệu"));
        return (await DtosAsync(actor, [id], ct))[0];
    }

    // ---- Tạo ----

    /// <summary>
    /// Tạo học liệu từ một nguồn của di sản đã xuất bản: đúng một trong ảnh, âm thanh, video (loại theo loại của nguồn) hoặc mô hình 3D đang xuất bản.
    /// Ảnh và mô hình 3D bắt buộc chữ thay thế; đoạn phát chỉ cho âm thanh, video; góc nhìn chỉ cho mô hình 3D.
    /// </summary>
    public async Task<LearningResourceDto> CreateAsync(Actor actor, CreateResourceRequest request, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var organizationId = actor.RequireOrganizationId();
        if ((request.MediaId is null) == (request.HeritageModelId is null))
            throw AppException.Validation("source", Messages.Invalid("Nguồn học liệu",
                "chọn đúng một nguồn: ảnh, âm thanh, video của di sản hoặc mô hình 3D của di sản"));

        var resource = new LearningResource { OrganizationId = organizationId, CreatedBy = actor.UserId, CreatedAt = Now() };
        string? defaultTitle;
        if (request.MediaId is { } mediaId)
        {
            var media = await db.Media.AsNoTracking()
                .Where(m => m.Id == mediaId)
                .Select(m => new { m.Id, m.MediaType, m.Url, m.Caption, m.EventId, HeritageId = m.HeritageId ?? m.Event!.Timeline!.HeritageId })
                .SingleOrDefaultAsync(ct);
            var heritage = media is null
                ? null
                : await db.Heritages.AsNoTracking().Where(h => h.Id == media.HeritageId && h.DeletedAt == null && h.Status == ContentStatus.PUBLISHED)
                    .Select(h => new { h.Name }).SingleOrDefaultAsync(ct);
            if (media is null || heritage is null || string.IsNullOrEmpty(media.Url))
                throw AppException.Validation("mediaId", Messages.Invalid("Nguồn học liệu", "phải là ảnh, âm thanh hoặc video của một di sản đã xuất bản"));
            if (media.EventId is { } eventId && !await db.Events.Where(EventVisibility.Shown).AnyAsync(e => e.Id == eventId, ct))
                throw AppException.Validation("mediaId", Messages.Invalid("Nguồn học liệu",
                    "sự kiện của nguồn này đã được thẩm định là không xác nhận, hãy chọn nguồn khác"));
            resource.ResourceType = LearningResourceRules.FromMediaType(media.MediaType)
                ?? throw AppException.Validation("mediaId", Messages.Invalid("Nguồn học liệu", "loại của nguồn phải là ảnh, âm thanh hoặc video"));
            resource.MediaId = media.Id;
            defaultTitle = media.Caption ?? $"{LearningResourceRules.NameOf(resource.ResourceType)} của {heritage.Name}";
        }
        else
        {
            var model = await db.HeritageModels.AsNoTracking().Include(m => m.Heritage)
                .SingleOrDefaultAsync(m => m.Id == request.HeritageModelId, ct);
            if (model is not { DeletedAt: null, Status: ContentStatus.PUBLISHED, Heritage: { DeletedAt: null, Status: ContentStatus.PUBLISHED } })
                throw AppException.Validation("heritageModelId", Messages.Invalid("Mô hình 3D",
                    "chỉ dùng được mô hình 3D đang xuất bản của di sản đã xuất bản"));
            resource.ResourceType = LearningResourceType.MODEL_3D;
            resource.HeritageModelId = model.Id;
            defaultTitle = model.Title ?? $"Mô hình 3D của {model.Heritage.Name}";
        }

        Apply(resource, request.Title, defaultTitle, request.AltText, null, request.StartSecond, request.EndSecond, request.CameraOrbit);
        db.LearningResources.Add(resource);
        await db.SaveChangesAsync(ct);
        return (await DtosAsync(actor, [resource.Id], ct))[0];
    }

    /// <summary>
    /// Tạo học liệu từ tệp tải lên kho tệp của nền tảng. Loại để trống thì nhận ra từ nội dung tệp. Ảnh xử lý như ảnh của thư viện di sản (bỏ EXIF, ảnh thu nhỏ).
    /// </summary>
    public async Task<LearningResourceDto> UploadAsync(Actor actor, UploadResourceRequest request, UploadedFile? file, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var organizationId = actor.RequireOrganizationId();
        if (request.Type == LearningResourceType.MODEL_3D)
            throw AppException.Validation("type", Messages.Invalid("Loại học liệu",
                "mô hình 3D không tải lên được, hãy chọn mô hình 3D đã xuất bản của di sản"));
        if (file is null || file.Content.Length == 0) throw AppException.Validation("file", Messages.Required("tệp học liệu"));

        var format = LearningResourceRules.Detect(file.Content);
        var type = request.Type ?? format switch
        {
            LearningResourceRules.MediaFileFormat.Mp3 or LearningResourceRules.MediaFileFormat.M4a or LearningResourceRules.MediaFileFormat.Ogg
                => LearningResourceType.AUDIO,
            LearningResourceRules.MediaFileFormat.Mp4 or LearningResourceRules.MediaFileFormat.WebM => LearningResourceType.VIDEO,
            _ => LearningResourceType.IMAGE,
        };

        var resource = new LearningResource
        {
            OrganizationId = organizationId, CreatedBy = actor.UserId, CreatedAt = Now(), ResourceType = type,
        };
        // Kiểm các trường chữ trước khi xử lý và lưu tệp; đường dẫn tệp điền sau.
        Apply(resource, request.Title, null, request.AltText, request.Credit, request.StartSecond, request.EndSecond, null, requireTitle: true);

        var id = Guid.NewGuid();
        var saved = new List<string>();
        try
        {
            switch (type)
            {
                case LearningResourceType.IMAGE:
                {
                    var image = UploadedImages.Process(file, images.Process);
                    var key = StoredFileRules.ImageKey(id, image.Extension);
                    var thumb = StoredFileRules.ThumbnailKey(id);
                    saved.Add(key);
                    await storage.SaveAsync(key, image.Content, ct);
                    saved.Add(thumb);
                    await storage.SaveAsync(thumb, image.Thumbnail, ct);
                    resource.FileUrl = storage.PublicUrl(key);
                    break;
                }
                case LearningResourceType.AUDIO:
                {
                    if (file.Content.Length > StoredFileRules.MaxAudioBytes)
                        throw AppException.Validation("file", Messages.Invalid("Tệp âm thanh", "tối đa 10 MB"));
                    if (format is not (LearningResourceRules.MediaFileFormat.Mp3 or LearningResourceRules.MediaFileFormat.M4a
                        or LearningResourceRules.MediaFileFormat.Ogg or LearningResourceRules.MediaFileFormat.Mp4))
                        throw AppException.Validation("file", Messages.Invalid("Tệp âm thanh", "chỉ nhận MP3, M4A hoặc OGG (xét theo nội dung tệp)"));
                    // Họ tệp ISO gắn nhãn chung (mp42, isom) mà giáo viên chọn loại âm thanh thì lưu là M4A.
                    var extension = LearningResourceRules.IsIsoContainer(format)
                        ? StoredFileRules.M4a
                        : LearningResourceRules.ExtensionOf(format);
                    var key = StoredFileRules.AudioKey(id, extension);
                    saved.Add(key);
                    await storage.SaveAsync(key, file.Content, ct);
                    resource.FileUrl = storage.PublicUrl(key);
                    break;
                }
                default:
                {
                    if (file.Content.Length > StoredFileRules.MaxVideoBytes)
                        throw AppException.Validation("file", Messages.Invalid("Tệp video", "tối đa 30 MB"));
                    if (format is not (LearningResourceRules.MediaFileFormat.Mp4 or LearningResourceRules.MediaFileFormat.WebM))
                        throw AppException.Validation("file", Messages.Invalid("Tệp video", "chỉ nhận MP4 hoặc WEBM (xét theo nội dung tệp)"));
                    var key = StoredFileRules.VideoKey(id, LearningResourceRules.ExtensionOf(format));
                    saved.Add(key);
                    await storage.SaveAsync(key, file.Content, ct);
                    resource.FileUrl = storage.PublicUrl(key);
                    break;
                }
            }

            db.LearningResources.Add(resource);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await DiscardAsync(saved);
            throw;
        }
        return (await DtosAsync(actor, [resource.Id], ct))[0];
    }

    // ---- Sửa, xóa ----

    /// <summary>
    /// Sửa tiêu đề, chữ thay thế, ghi công (tệp tải lên), đoạn phát, góc nhìn. Chỉ người tạo; học liệu đang nằm trong câu hỏi của bài kiểm tra thì không sửa được.
    /// </summary>
    public async Task<LearningResourceDto> UpdateAsync(Actor actor, long id, UpdateResourceRequest request, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var resource = await FindOwnAsync(actor, id, "sửa học liệu", ct);
        if (await InQuizAsync(id, ct))
            throw AppException.BusinessRule(Messages.Blocked("sửa học liệu",
                "Học liệu đang được dùng trong câu hỏi của bài kiểm tra nên chỉ xem được. Hãy tạo học liệu mới nếu muốn thay đổi."));

        var credit = resource.FileUrl is not null && resource.MediaId is null ? request.Credit : resource.Credit;
        Apply(resource, request.Title, null, request.AltText, credit, request.StartSecond, request.EndSecond, request.CameraOrbit, requireTitle: true);
        resource.UpdatedAt = Now();
        await db.SaveChangesAsync(ct);
        return (await DtosAsync(actor, [id], ct))[0];
    }

    /// <summary>Xóa mềm học liệu của mình: không còn trong thư viện, không gắn mới được; câu hỏi và phần bài học đã gắn vẫn hiện học liệu này.</summary>
    public async Task<DeleteResourceResultDto> DeleteAsync(Actor actor, long id, CancellationToken ct)
    {
        EnsureTeacher(actor);
        var resource = await FindOwnAsync(actor, id, "xóa học liệu", ct);
        resource.DeletedAt = Now();
        await db.SaveChangesAsync(ct);

        var (questions, sections) = await UsageAsync(id, ct);
        var message = questions + sections == 0
            ? "Đã xóa học liệu khỏi thư viện."
            : $"Đã xóa học liệu khỏi thư viện. {questions} câu hỏi và {sections} phần bài học đã gắn học liệu này vẫn hiện cho học sinh.";
        return new DeleteResourceResultDto(id, questions, sections, message);
    }

    // ---- Nội bộ ----

    /// <summary>Học liệu của trường và học liệu chung (kể cả đã xóa mềm).</summary>
    private IQueryable<LearningResource> Visible(long organizationId) =>
        db.LearningResources.AsNoTracking().Where(r => r.OrganizationId == null || r.OrganizationId == organizationId);

    private async Task<LearningResource> FindOwnAsync(Actor actor, long id, string action, CancellationToken ct)
    {
        var organizationId = actor.RequireOrganizationId();
        var resource = await db.LearningResources
            .SingleOrDefaultAsync(r => r.Id == id && r.DeletedAt == null && (r.OrganizationId == null || r.OrganizationId == organizationId), ct)
            ?? throw AppException.NotFound(Messages.NotFound(action, "học liệu"));
        if (resource.CreatedBy != actor.UserId)
            throw AppException.Forbidden(Messages.Blocked(action, "Chỉ người tạo học liệu sửa hoặc xóa được."));
        return resource;
    }

    private Task<bool> InQuizAsync(long id, CancellationToken ct) =>
        db.QuestionResources.AnyAsync(x => x.ResourceId == id && db.QuizQuestions.Any(qq => qq.QuestionId == x.QuestionId && qq.Quiz!.DeletedAt == null), ct);

    private async Task<(int Questions, int Sections)> UsageAsync(long id, CancellationToken ct) =>
        (await db.QuestionResources.CountAsync(x => x.ResourceId == id && x.Question!.DeletedAt == null, ct),
         await db.LessonSectionResources.CountAsync(x => x.ResourceId == id && x.Section!.Lesson!.DeletedAt == null, ct));

    /// <summary>DTO của các học liệu theo đúng thứ tự mã, kèm số câu hỏi, phần bài học đang dùng và quyền sửa của người xem.</summary>
    private async Task<List<LearningResourceDto>> DtosAsync(Actor actor, IReadOnlyList<long> ids, CancellationToken ct)
    {
        var resources = await db.LearningResources.AsNoTracking().WithSources().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var names = await LearningResourceReader.HeritageNamesAsync(db, resources.Values, ct);
        var questionCounts = await db.QuestionResources.Where(x => ids.Contains(x.ResourceId) && x.Question!.DeletedAt == null)
            .GroupBy(x => x.ResourceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var sectionCounts = await db.LessonSectionResources.Where(x => ids.Contains(x.ResourceId) && x.Section!.Lesson!.DeletedAt == null)
            .GroupBy(x => x.ResourceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var inQuiz = await db.QuestionResources
            .Where(x => ids.Contains(x.ResourceId) && db.QuizQuestions.Any(qq => qq.QuestionId == x.QuestionId && qq.Quiz!.DeletedAt == null))
            .Select(x => x.ResourceId).Distinct().ToListAsync(ct);

        return ids.Where(resources.ContainsKey).Select(id =>
        {
            var r = resources[id];
            var locked = inQuiz.Contains(id);
            return LearningResourceReader.ToDto(r, names, actor.UserId) with
            {
                QuestionCount = questionCounts.GetValueOrDefault(id),
                SectionCount = sectionCounts.GetValueOrDefault(id),
                InQuiz = locked,
                CanEdit = r.CreatedBy == actor.UserId && r.DeletedAt is null && !locked,
            };
        }).ToList();
    }

    /// <summary>
    /// Kiểm và ghi các trường người dùng nhập theo loại học liệu. Lỗi trả về theo trường (400).
    /// </summary>
    private static void Apply(LearningResource r, string? title, string? defaultTitle, string? altText, string? credit, int? start, int? end,
        string? cameraOrbit, bool requireTitle = false)
    {
        var errors = new Dictionary<string, string>();
        var cleanTitle = ValidationRules.TrimToNull(title);
        if (cleanTitle is null && (requireTitle || defaultTitle is null)) errors["title"] = Messages.Required("tiêu đề học liệu").Text;
        cleanTitle ??= defaultTitle?.Trim();
        if (cleanTitle is { Length: > LearningResourceRules.TitleMaxLength })
        {
            if (title is null) cleanTitle = cleanTitle[..LearningResourceRules.TitleMaxLength];
            else errors["title"] = Messages.Invalid("Tiêu đề", $"tối đa {LearningResourceRules.TitleMaxLength} ký tự").Text;
        }

        var cleanAlt = ValidationRules.TrimToNull(altText);
        if (cleanAlt is null && LearningResourceRules.RequiresAltText(r.ResourceType))
            errors["altText"] = Messages.Required($"chữ thay thế (mô tả ngắn cho học sinh không xem được {(r.ResourceType == LearningResourceType.IMAGE ? "ảnh" : "mô hình 3D")})").Text;
        else if (cleanAlt is { Length: > LearningResourceRules.AltTextMaxLength })
            errors["altText"] = Messages.Invalid("Chữ thay thế", $"tối đa {LearningResourceRules.AltTextMaxLength} ký tự").Text;

        var cleanCredit = ValidationRules.TrimToNull(credit);
        if (cleanCredit is { Length: > LearningResourceRules.CreditMaxLength })
            errors["credit"] = Messages.Invalid("Ghi công", $"tối đa {LearningResourceRules.CreditMaxLength} ký tự").Text;

        if (start is not null || end is not null)
        {
            if (!LearningResourceRules.HasClip(r.ResourceType))
                errors[start is not null ? "startSecond" : "endSecond"] = Messages.Invalid("Đoạn phát", "chỉ dùng cho âm thanh và video").Text;
            else if (LearningResourceRules.ClipProblem(start, end) is { } problem)
                errors[start is not null && (start < 0 || start > LearningResourceRules.MaxClipSecond) ? "startSecond" : "endSecond"] =
                    Messages.Invalid("Đoạn phát", problem).Text;
        }

        var orbit = ValidationRules.TrimToNull(cameraOrbit);
        if (orbit is not null)
        {
            if (r.ResourceType != LearningResourceType.MODEL_3D)
                errors["cameraOrbit"] = Messages.Invalid("Góc nhìn", "chỉ dùng cho mô hình 3D").Text;
            else if (!LearningResourceRules.IsValidCameraOrbit(orbit))
                errors["cameraOrbit"] = Messages.Invalid("Góc nhìn",
                    "ghi ba phần cách nhau bằng dấu cách: góc quay ngang, góc nghiêng (vd 45deg, 75deg) và khoảng cách (vd 105% hoặc 2m), phần nào để máy tự chọn ghi auto").Text;
            else orbit = LearningResourceRules.NormalizeCameraOrbit(orbit);
        }

        if (errors.Count > 0)
        {
            var first = errors.First();
            throw new AppException(400, new AppMessage(MessageCodes.Invalid, first.Value), errors);
        }

        r.Title = cleanTitle!;
        r.AltText = cleanAlt;
        r.Credit = cleanCredit;
        r.StartSecond = LearningResourceRules.HasClip(r.ResourceType) ? start : null;
        r.EndSecond = LearningResourceRules.HasClip(r.ResourceType) ? end : null;
        r.CameraOrbit = orbit;
    }

    private async Task DiscardAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception)
            {
                // Tệp thừa không được làm mất lỗi gốc.
            }
        }
    }

    private static void EnsureTeacher(Actor actor)
    {
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
    }

    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
