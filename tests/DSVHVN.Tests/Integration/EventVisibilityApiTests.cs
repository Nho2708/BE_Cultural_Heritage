using System.Net;
using DSVHVN.Application.Common;
using DSVHVN.Application.Discovery;
using DSVHVN.Application.Heritages;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Reconstructions;
using DSVHVN.Application.Resources;
using DSVHVN.Domain.Enums;
using DSVHVN.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static DSVHVN.Tests.Integration.DiscoveryTestKit;

namespace DSVHVN.Tests.Integration;

/// <summary>Các bước dùng chung: ghi lần thẩm định qua API và kịch bản phần công khai, chạy trên cả SQLite lẫn SQL Server.</summary>
internal sealed class EventVisibilityScenario(ApiFactory factory)
{
    public DiscoveryTestKit Discovery { get; } = new(factory);
    public HttpClient Http => Discovery.Http;

    public Task<EventVerificationDto> VerifyAsync(string admin, long eventId, VerificationResult result, long[]? references = null, DateTime? at = null) =>
        Expect(Http.PostAsync<EventVerificationDto>($"{Admin}/events/{eventId}/verifications",
            new { reviewerName = "PGS. Nguyễn Văn Sử", result, note = "Ghi chú", verifiedAt = at, referenceIds = references ?? [] }, admin), HttpStatusCode.Created);

    public Task<PublicTimelineDto> TimelineAsync(string slug) => Expect(Http.GetAsync<PublicTimelineDto>($"{Public}/heritages/{slug}/timeline"));

    /// <summary>
    /// Bốn sự kiện: đã xác nhận, không xác nhận, cần thêm nguồn, chưa thẩm định. Dòng thời gian, số sự kiện và bộ lọc thời kỳ bỏ sự kiện không xác nhận;
    /// giai đoạn chỉ còn sự kiện bị ẩn vẫn hiện; sự kiện xác nhận kèm nguồn, không có tên người thẩm định; thẩm định lại thì hiện lại.
    /// </summary>
    public async Task RejectedEventsDisappearFromThePublicSideAsync()
    {
        var admin = await Discovery.Api.AdminTokenAsync();
        var tag = Unique();
        var h = await Discovery.PublishedAsync(admin, new Spec("Chùa " + tag));
        var reference = h.References.Single();
        var ly = await Discovery.AddPhaseAsync(admin, h.Id, "Thời Lý", 1010, 1225);
        // Giai đoạn không ghi năm: di sản chỉ thuộc thời cận đại nhờ sự kiện năm 1890.
        var modern = await Discovery.AddPhaseAsync(admin, h.Id, "Thời cận đại", null, null);
        var confirmed = await Discovery.AddEventAsync(admin, ly.Id, "Dựng chùa", 1049);
        var rejected = await Discovery.AddEventAsync(admin, ly.Id, "Sự kiện sai", 1100);
        var needsMore = await Discovery.AddEventAsync(admin, ly.Id, "Trùng tu", 1105);
        var unverified = await Discovery.AddEventAsync(admin, ly.Id, "Đúc chuông", 1080);
        var onlyOne = await Discovery.AddEventAsync(admin, modern.Id, "Tu bổ lớn", 1890);

        async Task<int> InModernAsync() => (await Expect(Http.GetAsync<PagedResult<HeritageCardDto>>($"{Public}/heritages?keyword={tag}&period=MODERN"))).TotalItems;
        Assert.Equal(1, await InModernAsync());

        // Mô hình 3D gắn thẳng vào sự kiện: khách chỉ thấy khi sự kiện đã được xác nhận.
        const string scene = "{\"template\":\"pagoda-tower\"}";
        var ids = new[] { confirmed.Id, rejected.Id, needsMore.Id, unverified.Id };
        await factory.WithDbAsync(async db =>
        {
            foreach (var e in await db.Events.Where(e => ids.Contains(e.Id)).ToListAsync())
                (e.Model3dTitle, e.Model3dFormat, e.Model3dUrl, e.Model3dConfigJson) = ("Tháp", "THREEJS", "threejs://pagoda-tower", scene);
            return await db.SaveChangesAsync(CancellationToken.None);
        });

        var verifiedAt = DateTime.UtcNow.AddDays(-1);
        await VerifyAsync(admin, confirmed.Id, VerificationResult.REJECTED, at: DateTime.UtcNow.AddDays(-3));
        await VerifyAsync(admin, confirmed.Id, VerificationResult.CONFIRMED, [reference.Id], verifiedAt);
        await VerifyAsync(admin, rejected.Id, VerificationResult.CONFIRMED, [reference.Id], DateTime.UtcNow.AddDays(-2));
        await VerifyAsync(admin, rejected.Id, VerificationResult.REJECTED);
        // Ghi sau nhưng ngày thẩm định sớm hơn: không đè lần mới nhất.
        await VerifyAsync(admin, rejected.Id, VerificationResult.CONFIRMED, [reference.Id], DateTime.UtcNow.AddDays(-9));
        await VerifyAsync(admin, needsMore.Id, VerificationResult.NEEDS_MORE_SOURCES);
        await VerifyAsync(admin, onlyOne.Id, VerificationResult.REJECTED);

        var timeline = await TimelineAsync(h.Slug!);
        Assert.Equal([ly.Id, modern.Id], timeline.Phases.Select(p => p.Id).Order());
        Assert.Empty(timeline.Phases.Single(p => p.Id == modern.Id).Events);
        var events = timeline.Phases.Single(p => p.Id == ly.Id).Events;
        Assert.Equal([confirmed.Id, unverified.Id, needsMore.Id], events.Select(e => e.Id));
        Assert.Equal(("THREEJS", scene), (events[0].Model3dFormat, events[0].Model3dConfigJson));
        Assert.All(events.Skip(1), e => Assert.Equal((null, null, null, null), (e.Model3dTitle, e.Model3dFormat, e.Model3dUrl, e.Model3dConfigJson)));
        Assert.Null(events[1].Verification);
        Assert.Null(events[2].Verification);
        var verification = events[0].Verification!;
        Assert.Equal(verifiedAt, verification.VerifiedAt, TimeSpan.FromSeconds(1));
        Assert.Equal((reference.Title, reference.Url), (verification.Sources.Single().Title, verification.Sources.Single().Url));
        var raw = await (await Http.GetAsync($"{Public}/heritages/{h.Slug}/timeline")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("reviewerName", raw);
        Assert.DoesNotContain("PGS", raw);

        var detail = await Expect(Http.GetAsync<PublicHeritageDetailDto>($"{Public}/heritages/{h.Slug}"));
        Assert.True(detail.HasTimeline);
        Assert.Equal([(ly.Id, 3), (modern.Id, 0)], detail.Timeline.Select(t => (t.Id, t.EventCount)).Order());
        Assert.Equal(0, await InModernAsync());

        // Quản trị hệ thống vẫn thấy đủ; thẩm định lại khác "Không xác nhận" thì sự kiện hiện lại.
        var all = await Expect(Http.GetAsync<IReadOnlyList<HeritageEventVerificationDto>>($"{Admin}/heritages/{h.Id}/event-verifications", admin));
        Assert.Equal(5, all.Count);
        await VerifyAsync(admin, onlyOne.Id, VerificationResult.NEEDS_MORE_SOURCES);
        Assert.Single((await TimelineAsync(h.Slug!)).Phases.Single(p => p.Id == modern.Id).Events);
        Assert.Equal(1, await InModernAsync());
    }
}

/// <summary>
/// Sự kiện có lần thẩm định mới nhất "Không xác nhận" bị ẩn khỏi trang công khai và khỏi nguồn dùng cho việc mới (chọn mốc, học liệu, dữ liệu gửi AI);
/// mốc đã có trong bài học thì giữ, bản dịch đã có thì không mất.
/// </summary>
public sealed class EventVisibilityApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string T = LessonTestKit.Teacher;
    private readonly EventVisibilityScenario _v = new(factory);
    private readonly LessonTestKit _k = new(factory);
    private HttpClient Http => _k.Http;

    public Task InitializeAsync()
    {
        factory.Ai.Reset();
        factory.HeritageAi.Reset();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => InitializeAsync();

    [Fact]
    public Task Rejected_events_disappear_from_the_public_side_and_confirmed_ones_show_their_sources() =>
        _v.RejectedEventsDisappearFromThePublicSideAsync();

    [Fact]
    public async Task Teachers_cannot_pick_a_rejected_event_but_a_milestone_already_in_a_lesson_stays()
    {
        var (school, schoolClass) = await _k.SchoolWithClassAsync(2);
        var token = school.TeacherToken;
        var admin = await _k.Discovery.Api.AdminTokenAsync();
        var h = await _k.HeritageAsync("Hoàng thành", events: 4);
        var lesson = await _k.CreateLessonAsync(token, schoolClass.Id, [h.Id]);
        var materialsUrl = $"{T}/{lesson.Id}/materials";
        var events = (await Expect(Http.GetAsync<LessonMaterialsDto>(materialsUrl, token))).Events;
        var (kept, other) = (events[0], events[1]);
        var media = await AddEventImageAsync(admin, kept.EventId);

        object Milestone(long eventId, string? imageUrl = null) =>
            new { type = "MILESTONE", title = "Mốc", body = "Dời đô.", milestoneYear = 1010, eventId = (long?)eventId, imageUrl };
        await Expect(Http.PutAsync<LessonDetailDto>($"{T}/{lesson.Id}",
            new { sections = new[] { Milestone(kept.EventId, media.Url) } }, token));

        await _v.VerifyAsync(admin, kept.EventId, VerificationResult.REJECTED);
        await _v.VerifyAsync(admin, other.EventId, VerificationResult.REJECTED);

        // Danh sách để chọn không còn hai sự kiện và ảnh của sự kiện; bài cũ vẫn giữ mốc, hình và ghi công.
        var materials = await Expect(Http.GetAsync<LessonMaterialsDto>(materialsUrl, token));
        Assert.Equal(events.Skip(2).Select(e => e.EventId), materials.Events.Select(e => e.EventId));
        Assert.DoesNotContain(materials.Images, i => i.Url == media.Url);
        var after = (await _k.GetAsync(token, lesson.Id)).Sections.Single();
        Assert.Equal((kept.EventId, media.Url), (after.EventId!.Value, after.ImageUrl));
        Assert.NotNull(after.Image?.Credit);

        // Lưu lại bài: mốc và hình đã có thì giữ được, sự kiện bị ẩn khác thì không chọn mới được.
        await Expect(Http.PutAsync<LessonDetailDto>($"{T}/{lesson.Id}", new { sections = new[] { Milestone(kept.EventId, media.Url) } }, token));
        var refused = await Fail(Http.PutAsync<object>($"{T}/{lesson.Id}", new { sections = new[] { Milestone(other.EventId) } }, token),
            HttpStatusCode.BadRequest, "INVALID");
        Assert.Contains("không xác nhận", refused.Errors!["sections[0].eventId"]);
        var otherLesson = await _k.CreateLessonAsync(token, schoolClass.Id, [h.Id], "Bài mới");
        var refusedImage = await Fail(Http.PutAsync<object>($"{T}/{otherLesson.Id}",
            new { sections = new[] { new { type = "IMAGE", body = "Hình", imageUrl = media.Url } } }, token), HttpStatusCode.BadRequest, "INVALID");
        Assert.Contains("không xác nhận", refusedImage.Errors!["sections[0].imageUrl"]);

        // Nhân bản là bài mới: giữ chữ và năm của mốc, bỏ liên kết tới sự kiện bị ẩn.
        var copy = await DuplicateAsync(token, lesson.Id);
        Assert.Equal((1010, "Dời đô.", (long?)null), (copy.MilestoneYear, copy.Body, copy.EventId));

        // Dữ liệu gửi AI không có sự kiện bị ẩn.
        await _k.ComposeAsync(token, lesson.Id);
        var sent = factory.Ai.LastRequest!.Heritages.Single();
        Assert.Equal(events.Skip(2).Select(e => e.EventId), sent.Timeline.Select(t => t.EventId));
        Assert.DoesNotContain(sent.Images, i => i.Url == media.Url);
    }

    [Fact]
    public async Task Media_of_a_rejected_event_is_not_offered_as_a_learning_resource_while_existing_resources_stay()
    {
        var school = await _k.Classroom.SchoolAsync();
        var token = school.TeacherToken;
        var admin = await _k.Discovery.Api.AdminTokenAsync();
        var h = await _k.HeritageAsync("Hoàng thành", events: 1);
        var eventId = await factory.WithDbAsync(db => db.Events.Where(e => e.Timeline!.HeritageId == h.Id).Select(e => e.Id).SingleAsync());
        var media = await AddEventImageAsync(admin, eventId);
        var sourcesUrl = $"/api/v1/teacher/heritages/{h.Id}/resource-sources";
        Assert.Contains((await Expect(Http.GetAsync<ResourceSourcesDto>(sourcesUrl, token))).Images, i => i.MediaId == media.Id);
        var resource = await Expect(Http.PostAsync<LearningResourceDto>("/api/v1/teacher/resources", new { mediaId = media.Id, altText = "Chiếu dời đô" }, token),
            HttpStatusCode.Created);

        await _v.VerifyAsync(admin, eventId, VerificationResult.REJECTED);

        Assert.DoesNotContain((await Expect(Http.GetAsync<ResourceSourcesDto>(sourcesUrl, token))).Images, i => i.MediaId == media.Id);
        var refused = await Fail(Http.PostAsync<object>("/api/v1/teacher/resources", new { mediaId = media.Id, altText = "Chiếu dời đô" }, token),
            HttpStatusCode.BadRequest, "INVALID");
        Assert.Contains("không xác nhận", refused.Errors!["mediaId"]);
        var still = await Expect(Http.GetAsync<LearningResourceDto>($"/api/v1/teacher/resources/{resource.Id}", token));
        Assert.Equal((media.Url, true), (still.Url, still.Available));
        Assert.Null(still.FileFormat);
    }

    [Fact]
    public async Task Translating_again_skips_a_rejected_event_and_keeps_its_existing_translation()
    {
        var kit = new TranslationTestKit(factory);
        var admin = await kit.AdminAsync();
        var s = await kit.SeedAsync(admin);
        await kit.GenerateAsync(admin, s.Heritage.Id);
        Task<List<string>> EventNamesAsync() => kit.DbAsync(db => db.EventTranslations.AsNoTracking()
            .Where(t => t.EventId == s.Event.Id).OrderBy(t => t.LanguageCode).Select(t => t.Name).ToListAsync());
        Task<List<long>> CaptionsAsync() => kit.DbAsync(db => db.MediaTranslations.AsNoTracking()
            .Where(t => t.MediaId == s.EventMediaId).Select(t => t.Id).ToListAsync());
        var (names, captions) = (await EventNamesAsync(), await CaptionsAsync());
        Assert.NotEmpty(names);
        Assert.NotEmpty(captions);

        await _v.VerifyAsync(admin, s.Event.Id, VerificationResult.REJECTED);
        factory.HeritageAi.Reset();
        await kit.GenerateAsync(admin, s.Heritage.Id);

        Assert.NotEmpty(factory.HeritageAi.TranslateRequests);
        Assert.All(factory.HeritageAi.TranslateRequests, r =>
        {
            Assert.Empty(r.Content.Events);
            Assert.DoesNotContain(r.Content.Media, m => m.Id == s.EventMediaId);
            Assert.Contains(r.Content.Media, m => m.Id == s.HeritageMediaId);
        });
        Assert.Equal(names, await EventNamesAsync());
        Assert.Equal(captions, await CaptionsAsync());
    }

    private async Task<MediaDto> AddEventImageAsync(string admin, long eventId)
    {
        var heritageId = await factory.WithDbAsync(db => db.Events.Where(e => e.Id == eventId).Select(e => e.Timeline!.HeritageId).SingleAsync());
        return await factory.WhileUnpublishedAsync(heritageId, () => Expect(Http.PostAsync<MediaDto>($"{Admin}/events/{eventId}/media", new
        {
            mediaType = "IMAGE", url = $"https://upload.wikimedia.org/{Unique()}-su-kien.jpg", caption = "Chiếu dời đô",
            author = "Nguyễn Văn An", license = "CC BY-SA 4.0", source = "Wikimedia Commons",
        }, admin), HttpStatusCode.Created));
    }

    private async Task<LessonSectionDto> DuplicateAsync(string token, long lessonId)
    {
        var result = await Expect(Http.PostAsync<DuplicateLessonResultDto>($"{T}/{lessonId}/duplicate", new { gradeSubjectId = 8 }, token), HttpStatusCode.Created);
        return result.Lesson.Sections.Single();
    }
}

/// <summary>Cùng kịch bản phần công khai trên SQL Server thật: điều kiện lần thẩm định mới nhất dịch đúng sang SQL.</summary>
public sealed class EventVisibilitySqlServerTests(SqlServerApiFactory factory) : IClassFixture<SqlServerApiFactory>
{
    [LocalDbFact]
    public Task Rejected_events_disappear_from_the_public_side_on_sql_server() =>
        new EventVisibilityScenario(factory).RejectedEventsDisappearFromThePublicSideAsync();
}
