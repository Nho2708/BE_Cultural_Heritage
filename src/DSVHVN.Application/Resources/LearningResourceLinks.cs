using DSVHVN.Application.Common;
using DSVHVN.Domain.Resources;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Resources;

/// <summary>Một học liệu sẽ được gắn: học liệu có sẵn (<see cref="ExistingId"/>) hoặc bản sao mới chưa lưu (<see cref="Created"/>).</summary>
public sealed record ResourceRef(long? ExistingId, LearningResource? Created);

/// <summary>
/// Quy tắc gắn học liệu vào câu hỏi và phần bài học, và chép học liệu khi nhân bản câu hỏi, bài học.
/// <list type="bullet">
/// <item>Chỉ gắn học liệu của trường mình hoặc học liệu chung, chưa xóa; tối đa 3 học liệu, mỗi học liệu một lần.</item>
/// <item>Học liệu lấy từ di sản phải thuộc di sản của câu hỏi (với câu hỏi) hoặc một di sản của bài (với phần bài học), như quy tắc ảnh của câu và của phần;
/// tệp tải lên không gắn với di sản nên gắn được ở mọi nơi.</item>
/// <item>Mô hình 3D phải còn xuất bản khi gắn. Học liệu đã gắn từ trước (kể cả đã bị xóa khỏi thư viện) giữ được khi lưu lại.</item>
/// </list>
/// </summary>
public static class LearningResourceLinks
{
    /// <summary>Nạp các học liệu theo mã (kèm nguồn), không theo dõi thay đổi.</summary>
    public static async Task<Dictionary<long, LearningResource>> LoadAsync(IAppDbContext db, IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.LearningResources.AsNoTracking().WithSources().Where(r => list.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
    }

    /// <summary>
    /// Lỗi của danh sách học liệu muốn gắn (câu lỗi đầy đủ) hoặc null nếu hợp lệ.
    /// </summary>
    /// <param name="requested">Mã học liệu theo thứ tự hiển thị.</param>
    /// <param name="loaded">Học liệu đã nạp bằng <see cref="LoadAsync"/>.</param>
    /// <param name="organizationId">Trường của người gắn.</param>
    /// <param name="allowedHeritageIds">Di sản mà học liệu lấy từ di sản được phép thuộc về.</param>
    /// <param name="alreadyLinked">Học liệu đang gắn sẵn vào chính chỗ này (giữ được dù đã xóa khỏi thư viện hoặc mô hình đã ẩn).</param>
    /// <param name="max">Số học liệu tối đa.</param>
    /// <param name="ownerLabel">"câu hỏi" hoặc "phần bài học".</param>
    /// <param name="heritageLabel">"di sản của câu hỏi" hoặc "các di sản của bài".</param>
    public static string? Problem(IReadOnlyList<long> requested, IReadOnlyDictionary<long, LearningResource> loaded, long organizationId,
        IReadOnlySet<long> allowedHeritageIds, IReadOnlySet<long> alreadyLinked, int max, string ownerLabel, string heritageLabel)
    {
        string Invalid(string rule) => Messages.Invalid("Học liệu", rule).Text;

        if (requested.Count != requested.Distinct().Count()) return Invalid("mỗi học liệu chỉ gắn một lần");
        if (requested.Count > max) return Invalid($"tối đa {max} học liệu cho một {ownerLabel}");
        foreach (var id in requested)
        {
            var kept = alreadyLinked.Contains(id);
            if (!loaded.TryGetValue(id, out var r) || (!kept && r.OrganizationId is { } owner && owner != organizationId))
                return Invalid("có học liệu không tồn tại hoặc không thuộc trường của bạn");
            if (!kept && r.DeletedAt is not null) return Invalid($"học liệu \"{r.Title}\" đã bị xóa khỏi thư viện");
            if (LearningResourceReader.HeritageIdOf(r) is { } heritageId && !allowedHeritageIds.Contains(heritageId))
                return Invalid($"học liệu \"{r.Title}\" phải lấy từ {heritageLabel}");
            if (!kept && !LearningResourceReader.IsAvailable(r))
                return Invalid($"mô hình 3D của học liệu \"{r.Title}\" không còn xuất bản");
        }
        return null;
    }

    /// <summary>
    /// Học liệu để gắn vào bản sao (nhân bản câu hỏi, nhân bản bài học, dùng bài mẫu) theo thứ tự cũ: học liệu chung hoặc của trường người nhân bản, chưa xóa,
    /// thì dùng lại; học liệu của trường khác hoặc đã xóa thì chép thành học liệu mới của trường người nhân bản. Bỏ học liệu không giữ được
    /// (<paramref name="keep"/> trả false, hoặc mô hình 3D không còn xuất bản).
    /// </summary>
    public static List<ResourceRef> CopyFor(IEnumerable<LearningResource> ordered, Actor actor, Func<LearningResource, bool> keep, DateTime now)
    {
        var organizationId = actor.RequireOrganizationId();
        var result = new List<ResourceRef>();
        foreach (var r in ordered)
        {
            if (!keep(r) || !LearningResourceReader.IsAvailable(r)) continue;
            if (r.DeletedAt is null && (r.OrganizationId is null || r.OrganizationId == organizationId))
            {
                result.Add(new ResourceRef(r.Id, null));
                continue;
            }
            result.Add(new ResourceRef(null, new LearningResource
            {
                OrganizationId = organizationId,
                ResourceType = r.ResourceType,
                MediaId = r.MediaId,
                HeritageModelId = r.HeritageModelId,
                FileUrl = r.FileUrl,
                Title = r.Title,
                AltText = r.AltText,
                Credit = r.Credit,
                StartSecond = r.StartSecond,
                EndSecond = r.EndSecond,
                CameraOrbit = r.CameraOrbit,
                CreatedBy = actor.UserId,
                CreatedAt = now,
            }));
        }
        return result;
    }

    /// <summary>Gắn các học liệu vào câu hỏi theo thứ tự (câu chưa có dòng nối nào).</summary>
    public static void AttachToQuestion(DSVHVN.Domain.Questions.Question question, IEnumerable<ResourceRef> refs)
    {
        var order = 0;
        foreach (var r in refs)
        {
            var link = new QuestionResource { SortOrder = ++order };
            if (r.ExistingId is { } id) link.ResourceId = id;
            else link.Resource = r.Created;
            question.Resources.Add(link);
        }
    }

    /// <summary>Gắn các học liệu vào phần bài học theo thứ tự (phần chưa có dòng nối nào).</summary>
    public static void AttachToSection(DSVHVN.Domain.Lessons.LessonSection section, IEnumerable<ResourceRef> refs)
    {
        var order = 0;
        foreach (var r in refs)
        {
            var link = new LessonSectionResource { SortOrder = ++order };
            if (r.ExistingId is { } id) link.ResourceId = id;
            else link.Resource = r.Created;
            section.Resources.Add(link);
        }
    }

    /// <summary>
    /// Trước khi gỡ các dòng <c>media</c> khỏi thư viện của di sản hay sự kiện: học liệu lấy từ các dòng đó đổi sang giữ đường dẫn và ghi công của ảnh
    /// (như tệp tải lên), để câu hỏi và phần bài học đã gắn vẫn hiện cho học sinh. Người gọi lưu thay đổi cùng lúc gỡ media.
    /// </summary>
    public static async Task DetachMediaAsync(IAppDbContext db, IReadOnlyCollection<long> mediaIds, CancellationToken ct)
    {
        if (mediaIds.Count == 0) return;
        var resources = await db.LearningResources.Include(r => r.Media)
            .Where(r => r.MediaId != null && mediaIds.Contains(r.MediaId.Value)).ToListAsync(ct);
        foreach (var r in resources)
        {
            var media = r.Media!;
            r.FileUrl = Truncate(media.Url ?? string.Empty, LearningResourceRules.UrlMaxLength);
            r.Credit ??= media.Credit is null ? null : Truncate(media.Credit, LearningResourceRules.CreditMaxLength);
            r.MediaId = null;
            r.Media = null;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
