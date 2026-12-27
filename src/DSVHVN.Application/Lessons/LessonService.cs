using DSVHVN.Application.Billing;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Application.Heritages;
using DSVHVN.Application.Curriculum;
using DSVHVN.Application.Quizzes;
using DSVHVN.Application.Resources;
using DSVHVN.Application.Speech;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Lessons;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Lessons;

/// <summary>
/// Phạm vi bài học của giáo viên: bài do chính người gọi soạn, thuộc trường của mình, chưa xóa mềm.
/// Bài của giáo viên khác (kể cả cùng trường) hay của trường khác đều như không tồn tại (404).
/// </summary>
internal static class LessonScope
{
    public static IQueryable<Lesson> LessonsOf(this IAppDbContext db, Actor actor)
    {
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
        var orgId = actor.RequireOrganizationId();
        return db.Lessons.Where(l => l.TeacherId == actor.UserId && l.DeletedAt == null && l.OrganizationId == orgId);
    }

    /// <summary>Bài của giáo viên kèm môn của khối (và môn) và các phần nội dung.</summary>
    public static async Task<Lesson> FindLessonAsync(this IAppDbContext db, Actor actor, long lessonId, string action, bool tracking,
        CancellationToken ct)
    {
        var query = db.LessonsOf(actor).Include(l => l.GradeSubject).ThenInclude(g => g!.Subject)
            .Include(l => l.Sections).ThenInclude(s => s.Resources).AsQueryable();
        if (!tracking) query = query.AsNoTracking();
        return await query.SingleOrDefaultAsync(l => l.Id == lessonId, ct)
               ?? throw AppException.NotFound(Messages.NotFound(action, "bài học của bạn"));
    }
}

/// <summary>Nguồn mã bài học; tách thành giao diện để kiểm thử ép được trường hợp trùng mã.</summary>
public interface ILessonCodeGenerator
{
    string NewCode();
}

public sealed class RandomLessonCodeGenerator : ILessonCodeGenerator
{
    public string NewCode() => LessonCodes.NewCode();
}

/// <summary>Dựng chi tiết bài học cho giáo viên: nội dung, khung của cấp, điều kiện xuất bản, bài kiểm tra, hạn mức lượt AI.</summary>
public sealed class LessonDetailBuilder(IAppDbContext db, PlanGuard plans, LessonMaterialService materialService)
{
    /// <summary>Người gọi phải nạp sẵn <c>GradeSubject</c> (kèm <c>Subject</c>) và <c>Sections</c> của bài.</summary>
    public async Task<LessonDetailDto> BuildAsync(Lesson lesson, CancellationToken ct)
    {
        var grade = lesson.GradeSubject!.GradeId;
        var level = SchoolClass.SchoolLevelOf(grade);
        var frame = LessonFrames.For(level);

        var heritages = await LoadHeritagesAsync(lesson.Id, ct);
        var materials = await materialService.LoadAsync(heritages.Select(h => h.Id).ToList(), ct);
        var sections = lesson.Sections.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var keyPoints = LessonJson.ParseKeyPoints(lesson.KeyPoints);

        var views = sections.Select(LessonMapper.ToView).ToList();
        var check = LessonChecks.Evaluate(level, new LessonContent(lesson.Title,
            heritages.Count(h => h.Status == ContentStatus.PUBLISHED), lesson.Summary, keyPoints, views));
        var words = LessonChecks.MainWordCount(lesson.Summary, views.Where(v => frame.Allows(v.Type)));

        var quizCount = await db.Quizzes.CountAsync(q => q.LessonId == lesson.Id && q.DeletedAt == null, ct);
        var quota = await plans.GetAiQuotaAsync(lesson.OrganizationId, ct);
        var sample = lesson.SampleStatus is null
            ? null
            : LessonSampleMapper.ToDto(lesson, (await LessonSampleMapper.UseCountsAsync(db, [lesson.Id], ct)).GetValueOrDefault(lesson.Id));
        var topics = (await CurriculumTopicLookup.ForLessonsAsync(db, [(lesson.Id, grade)], ct)).GetValueOrDefault(lesson.Id) ?? [];

        // Chi tiết bài chỉ người soạn xem: "đang dạy lớp" tính theo người soạn.
        var owner = new Actor(lesson.TeacherId, RoleCode.TEACHER, lesson.OrganizationId, null);
        var assignments = await AssignmentReader.LoadAsync(db, owner, db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == lesson.Id), ct);
        var single = assignments.Count == 1 ? assignments[0] : null;

        var resources = await LearningResourceReader.ForSectionsAsync(db, sections.Where(s => s.Id != 0).Select(s => s.Id).ToList(), lesson.TeacherId, ct);

        return new LessonDetailDto(
            lesson.Id, lesson.Title, single?.ClassId, single?.ClassName, grade, level, SchoolLevels.NameOf(level),
            lesson.Status, single?.AccessCode, single?.AccessPath,
            lesson.Summary, keyPoints,
            sections.Select(s => LessonMapper.ToDto(s, materials) with { Resources = resources.GetValueOrDefault(s.Id) ?? [] }).ToList(), heritages,
            LessonFrameDto.From(frame), words, LessonMapper.ToDto(check), quizCount, quota, lesson.CreatedAt, lesson.UpdatedAt, sample, topics,
            lesson.GradeSubjectId, lesson.GradeSubject.Subject?.Name, lesson.CurriculumTopicId, assignments);
    }

    /// <summary>Di sản của bài chưa xóa mềm (kể cả đã ẩn: giáo viên cần thấy để thay).</summary>
    public async Task<List<LessonHeritageDto>> LoadHeritagesAsync(long lessonId, CancellationToken ct) =>
        await db.LessonHeritages.AsNoTracking()
            .Where(lh => lh.LessonId == lessonId && lh.Heritage!.DeletedAt == null)
            .OrderBy(lh => lh.HeritageId)
            .Select(lh => new LessonHeritageDto(lh.HeritageId, lh.Heritage!.Slug, lh.Heritage.Name, lh.Heritage.ThumbnailUrl, lh.Heritage.Status))
            .ToListAsync(ct);
}

/// <summary>
/// Bài học của giáo viên (màn hình Bài học của tôi, Tạo bài học, Soạn bài học, Nhân bản bài học). Bài là của riêng giáo viên soạn, dành cho MỘT môn
/// của một khối (cấp của bài là cấp của khối) và không gắn lớp: xuất bản xong thì giao cho các lớp ở <see cref="TeachingPlanService"/>, mỗi lớp một mã bài học.
/// Trạng thái: Nháp, Đã xuất bản và Lưu trữ; không trở về Nháp.
/// </summary>
public sealed class LessonService(
    IAppDbContext db,
    RequestValidator validator,
    PlanGuard plans,
    LessonMaterialService materialService,
    LessonDetailBuilder detailBuilder,
    LessonCodeIssuer codeIssuer,
    SpeechWarmUp speechWarmUp,
    TimeProvider clock)
{
    // ---- Danh sách, chi tiết, thư viện ----

    public async Task<LessonPageDto> ListAsync(Actor actor, LessonListQuery query, CancellationToken ct)
    {
        var lessons = db.LessonsOf(actor).AsNoTracking();
        if (query.ClassId is { } classId) lessons = lessons.Where(l => l.Plannings.Any(pl => pl.Assignments.Any(al => al.ClassId == classId)));
        if (query.GradeSubjectId is { } gradeSubjectId) lessons = lessons.Where(l => l.GradeSubjectId == gradeSubjectId);
        if (query.Grade is { } grade) lessons = lessons.Where(l => l.GradeSubject!.GradeId == grade);
        if (query.Status is { } status) lessons = lessons.Where(l => l.Status == status);
        if (query.HeritageType is { } type)
            lessons = lessons.Where(l => l.Heritages.Any(h => h.Heritage!.HeritageType == type));
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            lessons = lessons.Where(l => l.Title != null && l.Title.Contains(keyword));
        }
        if (query.Difficulty is { } difficulty)
        {
            // Độ khó của bài không lưu: tính từ các câu trong các bài kiểm tra chưa xóa của bài; bài chưa có bài kiểm tra nào có câu thì không khớp mức nào.
            var allDifficulties = await LessonDifficultyReader.ReadAsync(db, lessons.Select(l => l.Id), ct);
            var matching = allDifficulties.Where(x => x.Value == difficulty).Select(x => x.Key).ToList();
            lessons = lessons.Where(l => matching.Contains(l.Id));
        }

        var rows = lessons
            .OrderByDescending(l => l.UpdatedAt ?? l.CreatedAt).ThenByDescending(l => l.Id)
            .Select(l => new
            {
                Lesson = l,
                l.GradeSubject!.GradeId,
                SubjectName = l.GradeSubject.Subject!.Name,
                Quizzes = db.Quizzes.Count(q => q.LessonId == l.Id && q.DeletedAt == null),
            });
        var page = await rows.ToPagedAsync(query.Page, query.PageSize, ct);

        var ids = page.Items.Select(r => r.Lesson.Id).ToList();
        var heritageRows = await db.LessonHeritages.AsNoTracking()
            .Where(lh => ids.Contains(lh.LessonId) && lh.Heritage!.DeletedAt == null)
            .OrderBy(lh => lh.HeritageId)
            .Select(lh => new { lh.LessonId, Dto = new LessonHeritageDto(lh.HeritageId, lh.Heritage!.Slug, lh.Heritage.Name, lh.Heritage.ThumbnailUrl, lh.Heritage.Status) })
            .ToListAsync(ct);
        var byLesson = heritageRows.ToLookup(h => h.LessonId, h => h.Dto);
        var difficulties = await LessonDifficultyReader.ReadAsync(db, ids, ct);
        var inLibrary = page.Items.Where(r => r.Lesson.SampleStatus is not null).Select(r => r.Lesson.Id).ToList();
        var useCounts = await LessonSampleMapper.UseCountsAsync(db, inLibrary, ct);
        var assigned = (await db.AssignedLessons.AsNoTracking()
                .Where(a => ids.Contains(a.PlannedLesson!.LessonId) && a.Class!.DeletedAt == null)
                .OrderBy(a => a.Class!.Name).ThenBy(a => a.Id)
                .Select(a => new { a.PlannedLesson!.LessonId, Dto = new LessonAssignmentBriefDto(a.Id, a.ClassId, a.Class!.Name, a.AccessCode) })
                .ToListAsync(ct))
            .ToLookup(a => a.LessonId, a => a.Dto);

        var items = page.Items.Select(r =>
        {
            var level = difficulties.GetValueOrDefault(r.Lesson.Id);
            var classes = assigned[r.Lesson.Id].ToList();
            var single = classes.Count == 1 ? classes[0] : null;
            return new LessonRowDto(
                r.Lesson.Id, r.Lesson.Title, single?.ClassId, single?.ClassName, r.GradeId, SchoolClass.SchoolLevelOf(r.GradeId),
                r.Lesson.Status, single?.AccessCode, byLesson[r.Lesson.Id].ToList(), r.Quizzes, r.Lesson.CreatedAt, r.Lesson.UpdatedAt,
                level, LessonDifficulty.LabelOf(level),
                r.Lesson.SampleStatus is null ? null : LessonSampleMapper.ToDto(r.Lesson, useCounts.GetValueOrDefault(r.Lesson.Id)),
                r.Lesson.GradeSubjectId, r.SubjectName, r.Lesson.CurriculumTopicId, classes);
        }).ToList();
        return new LessonPageDto(items, page.Page, page.PageSize, page.TotalItems, page.TotalPages);
    }

    public async Task<LessonDetailDto> GetAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        var lesson = await db.FindLessonAsync(actor, lessonId, "xem bài học", tracking: false, ct);
        return await detailBuilder.BuildAsync(lesson, ct);
    }

    /// <summary>Ảnh và sự kiện của các di sản đang xuất bản của bài để chọn cho bước câu chuyện, hình, mốc thời gian.</summary>
    public async Task<LessonMaterialsDto> GetMaterialsAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        var lesson = await db.FindLessonAsync(actor, lessonId, "xem thư viện ảnh của bài học", tracking: false, ct);
        var materials = await materialService.LoadAsync(await PublishedHeritageIdsAsync(lesson.Id, ct), ct);
        return materials.ToDto();
    }

    // ---- Tạo ----

    /// <summary>
    /// Tạo bài học nháp cho một môn của khối: cần gói hiệu lực; môn của khối và môn học đang dùng; 1-10 di sản đã xuất bản; chủ đề chương trình (nếu chọn) đang dùng
    /// và cùng môn của khối. Cấp của bài là cấp của khối. Bài chưa giao lớp nào.
    /// </summary>
    public async Task<LessonDetailDto> CreateAsync(Actor actor, CreateLessonRequest request, CancellationToken ct)
    {
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
        var orgId = actor.RequireOrganizationId();
        await validator.EnsureValidAsync(request, ct);

        var gradeSubject = await GradeSubjectForLessonAsync(request.GradeSubjectId!.Value, currentId: null, ct);
        var topicId = await TopicForLessonAsync(request.CurriculumTopicId, gradeSubject.Id, ct);
        await EnsureEffectivePlanAsync(orgId, "tạo bài học", ct);
        var heritageIds = request.HeritageIds!.Distinct().ToList();
        await EnsureTeachableAsync(heritageIds, SchoolClass.SchoolLevelOf(gradeSubject.GradeId), ct);

        var lesson = new Lesson
        {
            TeacherId = actor.UserId,
            OrganizationId = orgId,
            GradeSubjectId = gradeSubject.Id,
            CurriculumTopicId = topicId,
            Title = request.Title!.Trim(),
            Status = ContentStatus.DRAFT,
            Heritages = heritageIds.Select(id => new LessonHeritage { HeritageId = id }).ToList(),
        };
        db.Lessons.Add(lesson);
        await db.SaveChangesAsync(ct);

        lesson.GradeSubject = gradeSubject;
        return await detailBuilder.BuildAsync(lesson, ct);
    }

    // ---- Lưu ----

    /// <summary>
    /// Lưu bài học (bài Nháp hoặc Đã xuất bản; bài Lưu trữ phải xuất bản lại mới sửa được). Nội dung phải đúng khung của cấp lớp: loại phần
    /// dùng được theo cấp, hình chọn trong thư viện ảnh của các di sản của bài, mốc nối với sự kiện của các di sản của bài. Độ dài ngoài khoảng của
    /// cấp chỉ cảnh báo. Bài đã xuất bản sửa được, thay đổi hiện ngay cho học sinh và vẫn phải giữ đủ điều kiện xuất bản; không đủ thì không lưu gì.
    /// Di sản của bài chỉ đổi được khi bài còn Nháp, và không bỏ được di sản mà bài kiểm tra của bài còn câu hỏi về nó (422).
    /// </summary>
    public async Task<LessonDetailDto> UpdateAsync(Actor actor, long lessonId, UpdateLessonRequest request, CancellationToken ct) =>
        (await SaveAsync(actor, lessonId, request, ct)).Lesson;

    /// <summary>
    /// Như <see cref="UpdateAsync"/> nhưng trả thêm cờ cho biết lần lưu này đổi nội dung của bài đang ở thư viện bài mẫu (đã được duyệt) nên bài tự về chờ duyệt lại
    /// (<c>sample_requested_at</c> = bây giờ, xóa người và lúc duyệt). Lưu mà không đổi gì (hoặc chỉ gửi lại đúng nội dung cũ) thì bài giữ trạng thái đã duyệt.
    /// </summary>
    public async Task<LessonSaveResult> SaveAsync(Actor actor, long lessonId, UpdateLessonRequest request, CancellationToken ct)
    {
        await validator.EnsureValidAsync(request, ct);
        var lesson = await db.FindLessonAsync(actor, lessonId, "lưu bài học", tracking: true, ct);
        if (lesson.Status == ContentStatus.ARCHIVED)
            throw AppException.BusinessRule(Messages.Blocked("lưu bài học", "Bài học đã lưu trữ. Hãy xuất bản lại trước khi sửa."));

        var levelBefore = SchoolClass.SchoolLevelOf(lesson.GradeSubject!.GradeId);
        if (request.GradeSubjectId is { } newGradeSubjectId && newGradeSubjectId != lesson.GradeSubjectId)
        {
            if (await db.PlannedLessons.AnyAsync(p => p.LessonId == lesson.Id, ct))
                throw AppException.BusinessRule(Messages.Blocked("đổi môn học của khối của bài",
                    "Bài đã nằm trong kế hoạch dạy học (đã giao cho lớp). Hãy nhân bản bài sang môn của khối khác."));
            var gradeSubject = await GradeSubjectForLessonAsync(newGradeSubjectId, lesson.GradeSubjectId, ct);
            lesson.GradeSubjectId = gradeSubject.Id;
            lesson.GradeSubject = gradeSubject;
            // Chủ đề cũ thuộc môn của khối cũ thì bỏ.
            if (lesson.CurriculumTopicId is not null && request.CurriculumTopicId is null) lesson.CurriculumTopicId = null;
        }
        if (request.CurriculumTopicId is { } topic)
            lesson.CurriculumTopicId = topic == 0 ? null : await TopicForLessonAsync(topic, lesson.GradeSubjectId, ct);

        var level = SchoolClass.SchoolLevelOf(lesson.GradeSubject!.GradeId);
        var frame = LessonFrames.For(level);

        var currentIds = await db.LessonHeritages.Where(lh => lh.LessonId == lesson.Id).Select(lh => lh.HeritageId).ToListAsync(ct);
        var newIds = request.HeritageIds is null ? currentIds : request.HeritageIds.Distinct().ToList();
        if (request.HeritageIds is not null && !newIds.ToHashSet().SetEquals(currentIds))
        {
            if (lesson.Status != ContentStatus.DRAFT)
                throw AppException.BusinessRule(Messages.Blocked("đổi di sản của bài", "Chỉ đổi được di sản khi bài học còn là bản nháp."));
            var removed = await db.LessonHeritages.Where(lh => lh.LessonId == lesson.Id && !newIds.Contains(lh.HeritageId)).ToListAsync(ct);
            await EnsureNoQuizQuestionsAboutAsync(lesson.Id, removed.Select(r => r.HeritageId).ToList(), ct);
            db.LessonHeritages.RemoveRange(removed);
            foreach (var id in newIds.Except(currentIds)) db.LessonHeritages.Add(new LessonHeritage { LessonId = lesson.Id, HeritageId = id });
        }

        // Di sản đã có trong bài giữ nguyên; di sản mới chọn, hoặc mọi di sản khi bài đổi cấp học, phải được cấp phép giảng dạy cho cấp của bài.
        await EnsureTeachableAsync(levelBefore == level ? newIds.Except(currentIds).ToList() : newIds, level, ct);

        var fingerprintBefore = lesson.SampleStatus == LessonSampleStatus.APPROVED ? ContentFingerprint(lesson, lesson.Sections, currentIds) : null;
        List<LessonSection>? rebuilt = null;

        var publishedIds = await PublishedHeritageIdsAsync(newIds, ct);
        if (request.Title is not null) lesson.Title = request.Title.Trim();
        if (request.Summary is not null) lesson.Summary = string.IsNullOrWhiteSpace(request.Summary) ? null : request.Summary.Trim();
        if (request.KeyPoints is not null) lesson.KeyPoints = LessonJson.SerializeKeyPoints(request.KeyPoints);

        if (request.Sections is not null)
        {
            var materials = await materialService.LoadAsync(publishedIds, ct);
            var loadedResources = await LearningResourceLinks.LoadAsync(db, request.Sections.SelectMany(s => s.ResourceIds ?? []), ct);
            var resourceRules = new SectionResourceRules(loadedResources, actor.RequireOrganizationId(), publishedIds.ToHashSet(),
                lesson.Sections.SelectMany(s => s.Resources).Select(x => x.ResourceId).ToHashSet());
            var sections = BuildSections(request.Sections, frame, level, materials, lesson.Sections, now: Now, resourceRules);
            rebuilt = sections;
            db.LessonSections.RemoveRange(lesson.Sections);
            lesson.Sections = [];
            foreach (var section in sections)
            {
                section.LessonId = lesson.Id;
                db.LessonSections.Add(section);
                lesson.Sections.Add(section);
            }
        }
        else if (request.HeritageIds is not null)
        {
            // Bớt di sản mà không gửi lại các phần: hình và sự kiện của di sản vừa bớt không còn hợp lệ trong bài, nên gỡ khỏi các phần.
            var materials = await materialService.LoadAsync(publishedIds, ct);
            var linked = await LearningResourceLinks.LoadAsync(db, lesson.Sections.SelectMany(s => s.Resources).Select(x => x.ResourceId), ct);
            var allowed = publishedIds.ToHashSet();
            foreach (var s in lesson.Sections)
            {
                if (s.ImageUrl is not null && !materials.ImagesByUrl.ContainsKey(s.ImageUrl)) s.ImageUrl = null;
                if (s.EventId is { } e && !materials.EventsById.ContainsKey(e)) s.EventId = null;
                // Học liệu lấy từ di sản vừa bớt cũng gỡ khỏi phần (tệp tải lên thì giữ).
                foreach (var link in s.Resources.Where(x => linked.TryGetValue(x.ResourceId, out var r)
                             && LearningResourceReader.HeritageIdOf(r) is { } h && !allowed.Contains(h)).ToList())
                {
                    s.Resources.Remove(link);
                    db.LessonSectionResources.Remove(link);
                }
            }
        }

        lesson.UpdatedAt = Now;
        if (lesson.Status == ContentStatus.PUBLISHED)
        {
            var check = Evaluate(lesson, level, publishedIds.Count);
            if (!check.IsReady) throw new AppException(422, Messages.NotReady("lưu bài học đã xuất bản", check.Missing));
        }

        var sampleReset = fingerprintBefore is not null && fingerprintBefore != ContentFingerprint(lesson, rebuilt ?? lesson.Sections, newIds);
        if (sampleReset)
        {
            lesson.SampleStatus = LessonSampleStatus.PENDING;
            lesson.SampleRequestedAt = Now;
            lesson.SampleReviewedAt = null;
            lesson.SampleReviewedBy = null;
            lesson.SampleNote = null;
        }

        await db.SaveChangesAsync(ct);
        return new LessonSaveResult(await GetAsync(actor, lessonId, ct), sampleReset);
    }

    /// <summary>
    /// Dấu vân tay của phần mà quản trị đã duyệt: tiêu đề, tóm tắt, ý chính, các phần (loại, tiêu đề, chữ, hình, năm, sự kiện, nguồn theo thứ tự) và tập di sản.
    /// Hai lần lưu cho cùng dấu vân tay thì nội dung bài không đổi.
    /// </summary>
    private static string ContentFingerprint(Lesson lesson, IEnumerable<LessonSection> sections, IEnumerable<long> heritageIds)
    {
        var parts = new List<string>
        {
            lesson.Title ?? string.Empty, lesson.Summary ?? string.Empty, lesson.KeyPoints ?? string.Empty,
            string.Join(',', heritageIds.Distinct().Order()),
        };
        parts.AddRange(sections.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).Select(s =>
            string.Join('\u001f', s.SectionType, s.Title, s.Body, s.ImageUrl, s.MilestoneYear, s.EventId, s.SourceCitation,
                string.Join(',', s.Resources.OrderBy(x => x.SortOrder).Select(x => x.ResourceId)))));
        return string.Join('\u001e', parts);
    }

    // ---- Xuất bản, lưu trữ, xóa ----

    /// <summary>
    /// Xuất bản bài Nháp hoặc xuất bản lại bài Lưu trữ, cần đủ điều kiện xuất bản. Không cần gói hiệu lực. Xuất bản KHÔNG tự sinh mã: giáo viên giao bài cho lớp
    /// để có mã của từng lớp. Riêng bài đã giao lớp mà lớp chưa có mã (bài nháp chuyển từ dữ liệu cũ) thì lần xuất bản này sinh mã cho các lớp đó
    /// (<c>BH</c> + 6 ký tự; trùng thì thử mã khác, tối đa 5 lần). Xuất bản bài đã xuất bản không đổi gì. Các lần xuất bản của cùng một bài chạy tuần tự.
    /// </summary>
    public async Task<PublishLessonResultDto> PublishAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.LessonsOf(actor).AnyAsync(l => l.Id == lessonId, ct))
            throw AppException.NotFound(Messages.NotFound("xuất bản bài học", "bài học của bạn"));
        await db.LockLessonAsync(lessonId, ct);

        var lesson = await db.FindLessonAsync(actor, lessonId, "xuất bản bài học", tracking: true, ct);
        var level = SchoolClass.SchoolLevelOf(lesson.GradeSubject!.GradeId);

        var codesCreated = 0;
        var becamePublished = false;
        if (lesson.Status != ContentStatus.PUBLISHED)
        {
            var publishedIds = await PublishedHeritageIdsAsync(lesson.Id, ct);
            var check = Evaluate(lesson, level, publishedIds.Count);
            if (!check.IsReady) throw new AppException(422, Messages.NotReady("xuất bản bài học", check.Missing));

            lesson.Status = ContentStatus.PUBLISHED;
            lesson.UpdatedAt = Now;
            becamePublished = true;
            var withoutCode = await db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == lesson.Id && a.AccessCode == null).ToListAsync(ct);
            codesCreated = await codeIssuer.IssueAndSaveAsync(withoutCode, ct);
        }
        await tx.CommitAsync(ct);

        // Bài cấp 1 vừa xuất bản thì xếp các câu sẽ đọc to vào hàng đợi tạo giọng nền; không chờ và không bao giờ làm hỏng lần xuất bản.
        if (becamePublished) await speechWarmUp.WarmLessonAsync(lessonId, ct);

        var detail = await GetAsync(actor, lessonId, ct);
        var assignments = detail.Assignments ?? [];
        var message = becamePublished && (codesCreated > 0 || assignments.Count == 0)
            ? Messages.LessonPublished(assignments.Where(a => a.AccessCode is not null).Select(a => (a.ClassName ?? string.Empty, a.AccessCode!)).ToList())
            : Messages.Success("Xuất bản bài học");
        return new PublishLessonResultDto(detail, codesCreated > 0, detail.AccessCode, message.Text);
    }

    /// <summary>
    /// Lưu trữ bài Đã xuất bản: học sinh không mở bằng mã được nữa, kết quả cũ giữ nguyên. Bị chặn khi bài còn bài kiểm tra đang mở
    /// (đã phát hành, chưa tới giờ đóng). Bài Nháp không lưu trữ (xóa nếu không dùng nữa).
    /// </summary>
    public async Task<LessonDetailDto> ArchiveAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        var lesson = await db.FindLessonAsync(actor, lessonId, "lưu trữ bài học", tracking: true, ct);
        if (lesson.Status == ContentStatus.ARCHIVED) return await detailBuilder.BuildAsync(lesson, ct);
        if (lesson.Status != ContentStatus.PUBLISHED)
            throw AppException.BusinessRule(Messages.Blocked("lưu trữ bài học", "Chỉ lưu trữ được bài học đã xuất bản. Bài nháp thì xóa nếu không dùng nữa."));

        var now = clock.GetUtcNow().UtcDateTime;
        var hasOpenQuiz = await db.QuizSessions.AnyAsync(x => x.Quiz!.LessonId == lessonId && x.Quiz.DeletedAt == null
            && x.Quiz.Status == QuizStatus.PUBLISHED && x.Status == QuizSessionStatus.ACTIVE && (x.CloseAt == null || x.CloseAt > now), ct);
        if (hasOpenQuiz)
            throw AppException.BusinessRule(Messages.Blocked("lưu trữ bài học", "Bài học còn bài kiểm tra đang mở. Hãy đóng bài kiểm tra trước."));

        lesson.Status = ContentStatus.ARCHIVED;
        lesson.UpdatedAt = Now;
        ClearSample(lesson);
        await db.SaveChangesAsync(ct);
        return await detailBuilder.BuildAsync(lesson, ct);
    }

    /// <summary>Xóa mềm bài chưa có bài kiểm tra nào; bài đã có bài kiểm tra chỉ lưu trữ. Mã bài học của bài đã xóa không cấp lại.</summary>
    public async Task DeleteAsync(Actor actor, long lessonId, CancellationToken ct)
    {
        var lesson = await db.FindLessonAsync(actor, lessonId, "xóa bài học", tracking: true, ct);
        if (await db.Quizzes.AnyAsync(q => q.LessonId == lessonId && q.DeletedAt == null, ct))
            throw AppException.BusinessRule(Messages.Blocked("xóa bài học", "Bài học đã có bài kiểm tra. Hãy lưu trữ bài học thay vì xóa."));
        lesson.DeletedAt = Now;
        ClearSample(lesson);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Lưu trữ, xóa hoặc rút bài: trạng thái thư viện về NULL, xóa cả lúc đề xuất, lúc và người duyệt, lý do.</summary>
    internal static void ClearSample(Lesson lesson)
    {
        lesson.SampleStatus = null;
        lesson.SampleRequestedAt = null;
        lesson.SampleReviewedAt = null;
        lesson.SampleReviewedBy = null;
        lesson.SampleNote = null;
    }

    // ---- Nhân bản ----

    /// <summary>
    /// Nhân bản bài (mọi trạng thái) thành bài Nháp mới cho một môn của khối (mặc định cùng môn của khối với bài gốc), cần gói hiệu lực, không tốn lượt AI.
    /// Bài mới chưa giao lớp nào; chép tiêu đề, tóm tắt, ý chính, các phần nội dung và di sản (di sản đã ẩn bị bỏ và báo số lượng; hình và mốc
    /// lấy từ di sản bị bỏ cũng bị gỡ). Môn của khối đích khác cấp thì vẫn chép nguyên nội dung kèm lời nhắc xem lại hoặc nhờ AI soạn lại.
    /// Tùy chọn <c>IncludeQuizzes</c> chép kèm các bài kiểm tra chưa xóa của bài thành bài kiểm tra nháp của bài mới: cùng câu, điểm, thứ tự, mô tả, độ khó,
    /// xáo câu, cho xem đáp án; giờ mở, giờ đóng để trống; câu đã ẩn hoặc xóa, câu có dạng hoặc cấp không dùng được ở cấp của lớp đích và câu về di sản không còn trong bài mới bị bỏ (báo số câu);
    /// thời gian làm chuẩn hóa theo cấp lớp đích. Không chép lượt làm bài. Bài gốc không đổi.
    /// </summary>
    public async Task<DuplicateLessonResultDto> DuplicateAsync(Actor actor, long lessonId, DuplicateLessonRequest request, CancellationToken ct)
    {
        if (actor.Role != RoleCode.TEACHER) throw AppException.Forbidden(Messages.Forbidden);
        var orgId = actor.RequireOrganizationId();
        await validator.EnsureValidAsync(request, ct);

        var source = await db.FindLessonAsync(actor, lessonId, "nhân bản bài học", tracking: false, ct);
        var target = request.GradeSubjectId is { } targetId && targetId != source.GradeSubjectId
            ? await GradeSubjectForLessonAsync(targetId, currentId: null, ct)
            : source.GradeSubject!;
        await EnsureEffectivePlanAsync(orgId, "nhân bản bài học", ct);

        var result = await CopyLessonAsync(actor, source, target, request.IncludeQuizzes, sampleSourceId: null, ct);
        return result with { Message = Messages.LessonDuplicated(TargetName(target), result.SkippedHeritages, result.CopiedQuizzes, result.SkippedQuestions).Text };
    }

    /// <summary>
    /// Phần lõi của nhân bản, dùng chung cho "Nhân bản bài học" và "Dùng bài mẫu" của thư viện: chép <paramref name="source"/> (đã nạp môn của khối và các phần)
    /// thành bài Nháp mới của giáo viên cho môn của khối <paramref name="target"/> ở trường của giáo viên (người gọi đã kiểm môn của khối, gói hiệu lực và quyền xem bài nguồn).
    /// Chủ đề chương trình chỉ giữ khi cùng môn của khối.
    /// Chép tiêu đề, tóm tắt, ý chính, các phần và di sản đang xuất bản; hình và mốc lấy từ di sản bị bỏ cũng bị gỡ. Chép kèm bài kiểm tra theo <see cref="QuizCopier"/>:
    /// câu đã ẩn hoặc xóa, câu về di sản không còn trong bài mới và câu không hợp cấp lớp đích bị bỏ; câu của giáo viên khác vẫn chép được vì ngân hàng câu hỏi dùng chung
    /// cho phép mọi giáo viên dùng câu đã duyệt trong bài kiểm tra của mình (xem <see cref="QuizQuestionRules"/>). <paramref name="sampleSourceId"/> ghi vào <c>source_lesson_id</c>
    /// để đếm lượt dùng của bài mẫu. Thông điệp trả về là câu của nhân bản; người gọi đổi sang câu của mình nếu cần.
    /// </summary>
    internal async Task<DuplicateLessonResultDto> CopyLessonAsync(Actor actor, Lesson source, GradeSubject target, bool includeQuizzes,
        long? sampleSourceId, CancellationToken ct)
    {
        var sourceHeritageIds = await db.LessonHeritages.AsNoTracking().Where(lh => lh.LessonId == source.Id)
            .Select(lh => lh.HeritageId).ToListAsync(ct);
        var keptIds = await TeachableHeritages.KeepAsync(db, sourceHeritageIds, SchoolClass.SchoolLevelOf(target.GradeId), ct);
        var skipped = sourceHeritageIds.Count - keptIds.Count;
        var materials = await materialService.LoadAsync(keptIds, ct);

        var copy = new Lesson
        {
            TeacherId = actor.UserId,
            OrganizationId = actor.RequireOrganizationId(),
            GradeSubjectId = target.Id,
            CurriculumTopicId = source.GradeSubjectId == target.Id ? source.CurriculumTopicId : null,
            Title = source.Title,
            Summary = source.Summary,
            KeyPoints = source.KeyPoints,
            Status = ContentStatus.DRAFT,
            SourceLessonId = sampleSourceId,
            Heritages = keptIds.Select(id => new LessonHeritage { HeritageId = id }).ToList(),
        };
        // Học liệu của các phần: dùng lại học liệu của trường mình hoặc học liệu chung; của trường khác (bài mẫu) thì chép thành học liệu của trường mình;
        // bỏ học liệu lấy từ di sản không còn trong bài.
        var sourceSectionIds = source.Sections.Select(s => s.Id).ToList();
        var sourceLinks = await db.LessonSectionResources.AsNoTracking().Where(x => sourceSectionIds.Contains(x.SectionId)).ToListAsync(ct);
        var sourceResources = await LearningResourceLinks.LoadAsync(db, sourceLinks.Select(x => x.ResourceId), ct);
        var kept = keptIds.ToHashSet();
        bool KeepResource(DSVHVN.Domain.Resources.LearningResource r) =>
            LearningResourceReader.HeritageIdOf(r) is not { } h || kept.Contains(h);

        var order = 0;
        foreach (var s in source.Sections.OrderBy(s => s.SortOrder).ThenBy(s => s.Id))
        {
            var imageOk = s.ImageUrl is null || materials.ImagesByUrl.ContainsKey(s.ImageUrl);
            if (!imageOk && s.SectionType == LessonSectionType.IMAGE) continue;
            var sectionCopy = new LessonSection
            {
                SectionType = s.SectionType,
                Title = s.Title,
                Body = s.Body,
                ImageUrl = imageOk ? s.ImageUrl : null,
                MilestoneYear = s.MilestoneYear,
                // Bài mới không nối tới sự kiện bị thẩm định "Không xác nhận"; chữ và năm của mốc vẫn giữ.
                EventId = s.EventId is { } e && materials.CanPickEvent(e) ? e : null,
                SourceCitation = s.SourceCitation,
                SortOrder = ++order,
            };
            var ordered = sourceLinks.Where(x => x.SectionId == s.Id).OrderBy(x => x.SortOrder)
                .Where(x => sourceResources.ContainsKey(x.ResourceId)).Select(x => sourceResources[x.ResourceId]);
            LearningResourceLinks.AttachToSection(sectionCopy, LearningResourceLinks.CopyFor(ordered, actor, KeepResource, Now));
            copy.Sections.Add(sectionCopy);
        }
        var targetLevel = SchoolClass.SchoolLevelOf(target.GradeId);
        var copiedQuizzes = 0;
        var skippedQuestions = 0;
        if (includeQuizzes)
        {
            var sourceQuizzes = await db.Quizzes.AsNoTracking()
                .Include(q => q.Questions).ThenInclude(x => x.Question)
                .Where(q => q.LessonId == source.Id && q.DeletedAt == null)
                .OrderBy(q => q.Id).ToListAsync(ct);
            foreach (var quiz in sourceQuizzes)
            {
                var (quizCopy, skippedHere) = QuizCopier.Copy(quiz, actor.UserId, name: null, targetLevel, keptIds.ToHashSet());
                quizCopy.Lesson = copy;
                db.Quizzes.Add(quizCopy);
                copiedQuizzes++;
                skippedQuestions += skippedHere;
            }
        }
        db.Lessons.Add(copy);
        await db.SaveChangesAsync(ct);

        var sourceLevel = SchoolClass.SchoolLevelOf(source.GradeSubject!.GradeId);
        var levelNotice = sourceLevel == targetLevel
            ? null
            : Messages.LessonLevelDiffers(TargetName(target), targetLevel, sourceLevel);

        var detail = await GetAsync(actor, copy.Id, ct);
        return new DuplicateLessonResultDto(detail, skipped, levelNotice, string.Empty, copiedQuizzes, skippedQuestions);
    }

    // ---- Nội bộ ----

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Tên môn của khối trong câu báo, ví dụ "môn Lịch sử và Địa lí khối 8".</summary>
    internal static string TargetName(GradeSubject gradeSubject) => $"môn {gradeSubject.Subject?.Name} khối {gradeSubject.GradeId}";

    /// <summary>
    /// Môn của khối cho bài học: phải có; khi chọn mới (khác <paramref name="currentId"/>) thì môn của khối và môn học đều phải đang dùng. Lỗi ở trường <c>gradeSubjectId</c>.
    /// </summary>
    internal async Task<GradeSubject> GradeSubjectForLessonAsync(int gradeSubjectId, int? currentId, CancellationToken ct)
    {
        var gradeSubject = await db.GradeSubjects.Include(gs => gs.Subject).SingleOrDefaultAsync(gs => gs.Id == gradeSubjectId, ct)
                           ?? throw AppException.Validation("gradeSubjectId", Messages.GradeSubjectMissing);
        if (gradeSubject.Id != currentId && !(gradeSubject.IsActive && gradeSubject.Subject!.IsActive))
            throw AppException.Validation("gradeSubjectId", Messages.GradeSubjectInactive(gradeSubject.Subject!.Name, gradeSubject.GradeId));
        return gradeSubject;
    }

    /// <summary>Chủ đề chương trình của bài (không bắt buộc): đang dùng và cùng môn của khối với bài. Lỗi ở trường <c>curriculumTopicId</c>.</summary>
    private async Task<int?> TopicForLessonAsync(int? topicId, int gradeSubjectId, CancellationToken ct)
    {
        if (topicId is not { } id || id == 0) return null;
        var ok = await db.CurriculumTopics.AnyAsync(t => t.Id == id && t.IsActive && t.GradeSubjectId == gradeSubjectId, ct);
        if (!ok)
            throw AppException.Validation("curriculumTopicId", Messages.Invalid("Chủ đề chương trình", "phải là chủ đề đang dùng của cùng môn học và khối với bài"));
        return id;
    }

    private async Task EnsureEffectivePlanAsync(long organizationId, string action, CancellationToken ct)
    {
        if (await plans.GetEffectiveAsync(organizationId, ct) is null) throw new AppException(422, Messages.PlanRequired(action));
    }

    private async Task EnsureTeachableAsync(IReadOnlyList<long> ids, int level, CancellationToken ct)
    {
        var allowed = await TeachableHeritages.KeepAsync(db, ids, level, ct);
        if (allowed.Count != ids.Count)
            throw AppException.Validation("heritageIds", Messages.Invalid("Di sản của bài", TeachableHeritages.Reason));
    }

    /// <summary>
    /// Không bỏ di sản khỏi bài học khi một bài kiểm tra chưa xóa của bài còn câu hỏi về di sản đó (bài kiểm tra chỉ chứa câu về di sản của bài học).
    /// Báo tên bài kiểm tra và di sản đầu tiên vướng.
    /// </summary>
    private async Task EnsureNoQuizQuestionsAboutAsync(long lessonId, IReadOnlyCollection<long> removedHeritageIds, CancellationToken ct)
    {
        if (removedHeritageIds.Count == 0) return;
        var blocking = await db.QuizQuestions.AsNoTracking()
            .Where(x => x.Quiz!.LessonId == lessonId && x.Quiz.DeletedAt == null && removedHeritageIds.Contains(x.Question!.HeritageId))
            .OrderBy(x => x.QuizId).ThenBy(x => x.SortOrder)
            .Select(x => new { QuizName = x.Quiz!.Name, HeritageName = x.Question!.Heritage!.Name })
            .FirstOrDefaultAsync(ct);
        if (blocking is not null)
            throw AppException.BusinessRule(Messages.LessonHeritageStillInQuiz(blocking.QuizName ?? string.Empty, blocking.HeritageName ?? string.Empty));
    }

    private async Task<List<long>> PublishedHeritageIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        await db.Heritages.AsNoTracking().Where(h => ids.Contains(h.Id) && h.DeletedAt == null && h.Status == ContentStatus.PUBLISHED)
            .Select(h => h.Id).ToListAsync(ct);

    private async Task<List<long>> PublishedHeritageIdsAsync(long lessonId, CancellationToken ct) =>
        await db.LessonHeritages.AsNoTracking()
            .Where(lh => lh.LessonId == lessonId && lh.Heritage!.DeletedAt == null && lh.Heritage.Status == ContentStatus.PUBLISHED)
            .Select(lh => lh.HeritageId).ToListAsync(ct);

    internal static LessonCheck Evaluate(Lesson lesson, int level, int publishedHeritageCount) =>
        LessonChecks.Evaluate(level, new LessonContent(lesson.Title, publishedHeritageCount, lesson.Summary,
            LessonJson.ParseKeyPoints(lesson.KeyPoints), lesson.Sections.OrderBy(s => s.SortOrder).Select(LessonMapper.ToView).ToList()));

    /// <summary>Điều kiện gắn học liệu vào phần: học liệu đã nạp, trường của giáo viên, di sản đã xuất bản của bài, học liệu đang gắn sẵn ở các phần của bài.</summary>
    private sealed record SectionResourceRules(
        IReadOnlyDictionary<long, DSVHVN.Domain.Resources.LearningResource> Loaded, long OrganizationId, IReadOnlySet<long> HeritageIds,
        IReadOnlySet<long> AlreadyLinked);

    /// <summary>
    /// Đổi các phần gửi lên thành thực thể theo thứ tự gửi, kiểm loại theo cấp, hình và sự kiện theo thư viện của các di sản của bài,
    /// sự kiện bị thẩm định "Không xác nhận" và hình của nó chỉ giữ được khi đã có trong bài (<paramref name="saved"/>), học liệu theo quy tắc gắn học liệu (<see cref="LearningResourceLinks.Problem"/>).
    /// </summary>
    private static List<LessonSection> BuildSections(IReadOnlyList<LessonSectionRequest> requests, LevelFrame frame, int level,
        LessonMaterials materials, IReadOnlyCollection<LessonSection> saved, DateTime now, SectionResourceRules resourceRules)
    {
        var savedEvents = saved.Select(s => s.EventId).OfType<long>().ToHashSet();
        var savedImages = saved.Select(s => s.ImageUrl).OfType<string>().ToHashSet();
        var sections = new List<LessonSection>(requests.Count);
        var errors = new Dictionary<string, string>();
        for (var i = 0; i < requests.Count; i++)
        {
            var r = requests[i];
            var type = r.Type!.Value;
            var at = $"sections[{i}]";
            if (!frame.Allows(type))
            {
                errors[$"{at}.type"] = Messages.Invalid("Loại phần", $"\"{LessonFrames.LabelOf(type)}\" không dùng được ở bài của lớp cấp {level}").Text;
                continue;
            }

            var imageUrl = ValidationRules.TrimToNull(r.ImageUrl);
            if (imageUrl is not null && !materials.ImagesByUrl.ContainsKey(imageUrl))
                errors[$"{at}.imageUrl"] = Messages.Invalid("Hình", "phải chọn từ thư viện ảnh của các di sản của bài").Text;
            else if (imageUrl is not null && !savedImages.Contains(imageUrl) && !materials.CanPickImage(imageUrl))
                errors[$"{at}.imageUrl"] = Messages.Invalid("Hình", "sự kiện của hình này đã được thẩm định là không xác nhận, hãy chọn hình khác").Text;

            long? eventId = null;
            if (type == LessonSectionType.MILESTONE && r.EventId is { } e)
            {
                if (materials.CanPickEvent(e) || (savedEvents.Contains(e) && materials.EventsById.ContainsKey(e))) eventId = e;
                else if (materials.EventsById.ContainsKey(e))
                    errors[$"{at}.eventId"] = Messages.Invalid("Sự kiện", "sự kiện này đã được thẩm định là không xác nhận, hãy chọn sự kiện khác").Text;
                else errors[$"{at}.eventId"] = Messages.Invalid("Sự kiện", "phải là sự kiện trên dòng thời gian của các di sản của bài").Text;
            }

            var resourceIds = r.ResourceIds ?? [];
            if (LearningResourceLinks.Problem(resourceIds, resourceRules.Loaded, resourceRules.OrganizationId, resourceRules.HeritageIds,
                    resourceRules.AlreadyLinked, LearningResourceRules.MaxPerSection, "phần bài học", "các di sản của bài") is { } resourceProblem)
                errors[$"{at}.resourceIds"] = resourceProblem;

            var section = new LessonSection
            {
                SectionType = type,
                Title = ValidationRules.TrimToNull(r.Title),
                Body = ValidationRules.TrimToNull(r.Body),
                ImageUrl = imageUrl,
                MilestoneYear = type == LessonSectionType.MILESTONE ? r.MilestoneYear : null,
                EventId = eventId,
                SourceCitation = type == LessonSectionType.SOURCE_EXCERPT ? ValidationRules.TrimToNull(r.SourceCitation) : null,
                SortOrder = i + 1,
                CreatedAt = now,
            };
            LearningResourceLinks.AttachToSection(section, resourceIds.Select(id => new ResourceRef(id, null)));
            sections.Add(section);
        }

        if (errors.Count > 0)
        {
            var first = errors.First();
            throw new AppException(400, new AppMessage(MessageCodes.Invalid, first.Value), errors);
        }
        return sections;
    }
}
