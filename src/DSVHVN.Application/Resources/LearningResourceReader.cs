using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Resources;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Resources;

/// <summary>
/// Đọc học liệu kèm nguồn và đổi sang DTO cho giáo viên, quản trị hệ thống (<see cref="LearningResourceDto"/>) và học sinh (<see cref="StudentResourceDto"/>).
/// Đường dẫn, ảnh xem trước, ghi công lấy theo nguồn: dòng media (đường dẫn, ảnh thu nhỏ của ảnh trong kho, ghi công của ảnh), mô hình 3D (tệp .glb hoặc cấu hình Three.js,
/// ảnh xem trước, ghi công của mô hình) hoặc tệp tải lên (đường dẫn trong kho, ảnh thu nhỏ của ảnh, ghi công giáo viên nhập).
/// Học liệu đã xóa mềm vẫn hiện ở câu hỏi và phần bài học đã gắn. Học sinh không thấy mô hình 3D đã bị gỡ, bị ẩn hoặc của di sản không còn xuất bản.
/// </summary>
public static class LearningResourceReader
{
    /// <summary>Học liệu kèm nguồn (media và sự kiện, mô hình 3D và di sản) và người tạo.</summary>
    public static IQueryable<LearningResource> WithSources(this IQueryable<LearningResource> query) =>
        query.Include(r => r.Media).ThenInclude(m => m!.Event).ThenInclude(e => e!.Timeline)
            .Include(r => r.HeritageModel).ThenInclude(m => m!.Heritage)
            .Include(r => r.Creator);

    /// <summary>Di sản của nguồn: di sản của ảnh, của sự kiện chứa ảnh, hoặc của mô hình 3D; null với tệp tải lên.</summary>
    public static long? HeritageIdOf(LearningResource r) =>
        r.Media is { } m ? m.HeritageId ?? m.Event?.Timeline?.HeritageId : r.HeritageModel?.HeritageId;

    public static LearningResourceSource SourceOf(LearningResource r) =>
        r.MediaId is not null ? LearningResourceSource.MEDIA : r.HeritageModelId is not null ? LearningResourceSource.MODEL : LearningResourceSource.FILE;

    /// <summary>Đường dẫn phát, ảnh xem trước và ghi công theo nguồn.</summary>
    public static (string? Url, string? Poster, string? Credit) Resolve(LearningResource r)
    {
        if (r.Media is { } m)
            return (m.Url, r.ResourceType == LearningResourceType.IMAGE ? StoredFileRules.ThumbnailUrlOf(m.Url) : null, m.Credit);
        if (r.HeritageModel is { } model) return (model.FileUrl, model.PosterUrl, model.Credit);
        return (r.FileUrl, r.ResourceType == LearningResourceType.IMAGE ? StoredFileRules.ThumbnailUrlOf(r.FileUrl) : null, r.Credit);
    }

    /// <summary>Mô hình 3D nguồn còn hiện được: chưa gỡ, đang xuất bản, di sản chưa xóa và đang xuất bản. Loại khác luôn hiện.</summary>
    public static bool IsAvailable(LearningResource r) =>
        r.ResourceType != LearningResourceType.MODEL_3D
        || r.HeritageModel is { DeletedAt: null, Status: ContentStatus.PUBLISHED, Heritage: { DeletedAt: null, Status: ContentStatus.PUBLISHED } };

    private static LearningResourceDto ToDto(LearningResource r, IReadOnlyDictionary<long, string?> heritageNames, long? viewerId)
    {
        var (url, poster, credit) = Resolve(r);
        var heritageId = HeritageIdOf(r);
        return new LearningResourceDto(
            r.Id, r.ResourceType, LearningResourceRules.NameOf(r.ResourceType), SourceOf(r), r.MediaId, r.HeritageModelId, heritageId,
            heritageId is { } h ? heritageNames.GetValueOrDefault(h) : null, r.Title, r.AltText, credit, url, poster,
            LearningResourceRules.IsEmbedPage(r.ResourceType, url), r.StartSecond, r.EndSecond, r.CameraOrbit, r.OrganizationId, r.OrganizationId is null,
            r.CreatedBy, r.Creator?.FullName, viewerId == r.CreatedBy, r.DeletedAt is not null, IsAvailable(r), r.CreatedAt, r.UpdatedAt)
        {
            FileFormat = r.HeritageModel?.FileFormat,
            SceneConfigJson = r.HeritageModel?.SceneConfigJson,
        };
    }

    /// <summary>Học liệu như học sinh thấy; null khi học sinh không được thấy (mô hình 3D đã gỡ hoặc ẩn, nguồn không còn đường dẫn).</summary>
    public static StudentResourceDto? ToStudentDto(LearningResource r)
    {
        if (!IsAvailable(r)) return null;
        var (url, poster, credit) = Resolve(r);
        if (string.IsNullOrEmpty(url)) return null;
        return new StudentResourceDto(r.Id, r.ResourceType, url, poster, r.AltText, r.StartSecond, r.EndSecond, r.CameraOrbit, r.Title, credit,
            LearningResourceRules.IsEmbedPage(r.ResourceType, url), r.HeritageModel?.FileFormat, r.HeritageModel?.SceneConfigJson);
    }

    /// <summary>Tên các di sản của nguồn của các học liệu.</summary>
    public static async Task<Dictionary<long, string?>> HeritageNamesAsync(IAppDbContext db, IEnumerable<LearningResource> resources, CancellationToken ct)
    {
        var ids = resources.Select(HeritageIdOf).OfType<long>().Distinct().ToList();
        if (ids.Count == 0) return [];
        return await db.Heritages.AsNoTracking().Where(h => ids.Contains(h.Id)).ToDictionaryAsync(h => h.Id, h => h.Name, ct);
    }

    /// <summary>DTO của các học liệu theo mã, kèm số câu hỏi, phần bài học đang dùng và quyền sửa của người xem.</summary>
    public static async Task<Dictionary<long, LearningResourceDto>> ToDtosAsync(IAppDbContext db, IEnumerable<LearningResource> source, long? viewerId,
        CancellationToken ct)
    {
        var resources = source.DistinctBy(r => r.Id).ToList();
        if (resources.Count == 0) return [];
        var ids = resources.Select(r => r.Id).ToList();
        var names = await HeritageNamesAsync(db, resources, ct);
        var questionCounts = await db.QuestionResources.Where(x => ids.Contains(x.ResourceId) && x.Question!.DeletedAt == null)
            .GroupBy(x => x.ResourceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var sectionCounts = await db.LessonSectionResources.Where(x => ids.Contains(x.ResourceId) && x.Section!.Lesson!.DeletedAt == null)
            .GroupBy(x => x.ResourceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var inQuiz = await db.QuestionResources
            .Where(x => ids.Contains(x.ResourceId) && db.QuizQuestions.Any(qq => qq.QuestionId == x.QuestionId && qq.Quiz!.DeletedAt == null))
            .Select(x => x.ResourceId).Distinct().ToListAsync(ct);

        return resources.ToDictionary(r => r.Id, r =>
        {
            var locked = inQuiz.Contains(r.Id);
            return ToDto(r, names, viewerId) with
            {
                QuestionCount = questionCounts.GetValueOrDefault(r.Id),
                SectionCount = sectionCounts.GetValueOrDefault(r.Id),
                InQuiz = locked,
                CanEdit = r.CreatedBy == viewerId && r.DeletedAt is null && !locked,
            };
        });
    }

    // ---- Theo câu hỏi ----

    private static async Task<List<(long Owner, LearningResource Resource)>> QuestionLinksAsync(IAppDbContext db, IReadOnlyCollection<long> questionIds,
        CancellationToken ct)
    {
        if (questionIds.Count == 0) return [];
        var links = await db.QuestionResources.AsNoTracking().Where(x => questionIds.Contains(x.QuestionId))
            .Include(x => x.Resource).ThenInclude(r => r!.Media).ThenInclude(m => m!.Event).ThenInclude(e => e!.Timeline)
            .Include(x => x.Resource).ThenInclude(r => r!.HeritageModel).ThenInclude(m => m!.Heritage)
            .Include(x => x.Resource).ThenInclude(r => r!.Creator)
            .ToListAsync(ct);
        return links.OrderBy(x => x.QuestionId).ThenBy(x => x.SortOrder).Select(x => (x.QuestionId, x.Resource!)).ToList();
    }

    /// <summary>Học liệu của các câu (giáo viên, quản trị hệ thống), theo thứ tự; câu không có học liệu không có khóa.</summary>
    public static async Task<Dictionary<long, List<LearningResourceDto>>> ForQuestionsAsync(IAppDbContext db, IReadOnlyCollection<long> questionIds,
        long? viewerId, CancellationToken ct)
    {
        var links = await QuestionLinksAsync(db, questionIds, ct);
        var dtos = await ToDtosAsync(db, links.Select(l => l.Resource), viewerId, ct);
        return links.GroupBy(l => l.Owner).ToDictionary(g => g.Key, g => g.Select(l => dtos[l.Resource.Id]).ToList());
    }

    /// <summary>Học liệu của các câu như học sinh thấy, theo thứ tự.</summary>
    public static async Task<Dictionary<long, List<StudentResourceDto>>> StudentForQuestionsAsync(IAppDbContext db, IReadOnlyCollection<long> questionIds,
        CancellationToken ct)
    {
        var links = await QuestionLinksAsync(db, questionIds, ct);
        return links.GroupBy(l => l.Owner).ToDictionary(g => g.Key, g => g.Select(l => ToStudentDto(l.Resource)).OfType<StudentResourceDto>().ToList());
    }

    // ---- Theo phần bài học ----

    private static async Task<List<(long Owner, LearningResource Resource)>> SectionLinksAsync(IAppDbContext db, IReadOnlyCollection<long> sectionIds,
        CancellationToken ct)
    {
        if (sectionIds.Count == 0) return [];
        var links = await db.LessonSectionResources.AsNoTracking().Where(x => sectionIds.Contains(x.SectionId))
            .Include(x => x.Resource).ThenInclude(r => r!.Media).ThenInclude(m => m!.Event).ThenInclude(e => e!.Timeline)
            .Include(x => x.Resource).ThenInclude(r => r!.HeritageModel).ThenInclude(m => m!.Heritage)
            .Include(x => x.Resource).ThenInclude(r => r!.Creator)
            .ToListAsync(ct);
        return links.OrderBy(x => x.SectionId).ThenBy(x => x.SortOrder).Select(x => (x.SectionId, x.Resource!)).ToList();
    }

    /// <summary>Học liệu của các phần bài học (giáo viên, quản trị hệ thống), theo thứ tự.</summary>
    public static async Task<Dictionary<long, List<LearningResourceDto>>> ForSectionsAsync(IAppDbContext db, IReadOnlyCollection<long> sectionIds,
        long? viewerId, CancellationToken ct)
    {
        var links = await SectionLinksAsync(db, sectionIds, ct);
        var dtos = await ToDtosAsync(db, links.Select(l => l.Resource), viewerId, ct);
        return links.GroupBy(l => l.Owner).ToDictionary(g => g.Key, g => g.Select(l => dtos[l.Resource.Id]).ToList());
    }

    /// <summary>Học liệu của các phần bài học như học sinh thấy, theo thứ tự.</summary>
    public static async Task<Dictionary<long, List<StudentResourceDto>>> StudentForSectionsAsync(IAppDbContext db, IReadOnlyCollection<long> sectionIds,
        CancellationToken ct)
    {
        var links = await SectionLinksAsync(db, sectionIds, ct);
        return links.GroupBy(l => l.Owner).ToDictionary(g => g.Key, g => g.Select(l => ToStudentDto(l.Resource)).OfType<StudentResourceDto>().ToList());
    }
}
