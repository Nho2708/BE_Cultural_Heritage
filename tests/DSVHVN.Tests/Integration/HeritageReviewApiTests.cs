using System.Net;
using DSVHVN.Application.Common;
using DSVHVN.Application.Discovery;
using DSVHVN.Application.Heritages;
using DSVHVN.Domain.Enums;
using DSVHVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using static DSVHVN.Tests.Integration.DiscoveryTestKit;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Quy trình thẩm định di sản qua HTTP: nộp, thẩm định chuyên môn và bản quyền, người nộp không tự thẩm định, xuất bản cần đạt cả hai, cấp phép giảng dạy theo cấp,
/// đổi nội dung thì phải thẩm định lại, giáo viên chỉ tìm được di sản được cấp phép cho cấp của mình, nhật ký thao tác.
/// </summary>
public sealed class HeritageReviewApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly DiscoveryTestKit _k = new(factory);
    private HttpClient Http => _k.Http;

    private sealed record Setup(string Author, string Reviewer, string Copyright, HeritageDetailDto Heritage, long EventId)
    {
        public string Url => $"{Admin}/heritages/{Heritage.Id}";
    }

    private async Task<Setup> SetupAsync()
    {
        var author = await _k.Api.AdminTokenAsync();
        var heritage = await _k.DraftAsync(author, new Spec("Chùa thẩm định " + Unique()));
        var phase = await _k.AddPhaseAsync(author, heritage.Id, "Thời Lý", 1009, 1225);
        var item = await _k.AddEventAsync(author, phase.Id, "Dựng chùa", 1049);
        return new Setup(author, await _k.Api.ReviewerTokenAsync(), await _k.Api.CopyrightReviewerTokenAsync(), heritage, item.Id);
    }

    private Task<HeritageReviewDto> SubmitAsync(Setup s) => Expect(Http.PostAsync<HeritageReviewDto>($"{s.Url}/review/submit", null, s.Author));

    private static object Decision(string kind, string decision = "APPROVED", string? reason = null) =>
        new { kind, decision, reason, reviewerUnit = "Khoa Lịch sử, Trường Đại học Sư phạm" };

    private Task<HeritageReviewDto> DecideAsync(Setup s, string kind, string decision = "APPROVED", string? reason = null) =>
        Expect(Http.PostAsync<HeritageReviewDto>($"{s.Url}/review/decisions", Decision(kind, decision, reason), kind == "EXPERT" ? s.Reviewer : s.Copyright));

    private Task VerifyEventAsync(Setup s) => Expect(Http.PostAsync<object>($"{Admin}/events/{s.EventId}/verifications",
        new { reviewerName = "PGS. Nguyễn Văn Sử", result = "CONFIRMED", referenceIds = new[] { s.Heritage.References.Single().Id } }, s.Reviewer), HttpStatusCode.Created);

    private async Task<HeritageReviewDto> VerifiedAsync(Setup s)
    {
        await SubmitAsync(s);
        await VerifyEventAsync(s);
        await DecideAsync(s, "EXPERT");
        return await DecideAsync(s, "COPYRIGHT");
    }

    private async Task<bool> TeacherFindsAsync(Setup s, int level) =>
        (await Expect(Http.GetAsync<PagedResult<HeritageCardDto>>(
            $"/api/v1/public/heritages?keyword={Uri.EscapeDataString(s.Heritage.Name!)}&teachingLevel={level}"))).Items.Any(h => h.Id == s.Heritage.Id);

    [Fact]
    public async Task A_heritage_is_published_only_after_another_admin_approves_both_reviews()
    {
        var s = await SetupAsync();
        await Fail(Http.PostAsync<object>($"{s.Url}/publish", null, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("EXPERT"), s.Reviewer), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        var submitted = await SubmitAsync(s);
        Assert.Equal((HeritageReviewStatus.SUBMITTED, 1, false), (submitted.Status, submitted.Version, submitted.CanReview));
        Assert.Equal(["Dựng chùa"], submitted.PendingEvents);
        var queue = await Expect(Http.GetAsync<PagedResult<HeritageSummaryDto>>($"{Admin}/heritages?reviewStatus=SUBMITTED&pageSize=100", s.Reviewer));
        Assert.Contains(queue.Items, h => h.Id == s.Heritage.Id && h.SubmittedAt is not null);

        var own = await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("COPYRIGHT"), s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("của chính mình", own.Message);
        var unverified = await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("EXPERT"), s.Reviewer), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("Dựng chùa", unverified.Message);

        await VerifyEventAsync(s);
        Assert.Equal(HeritageReviewStatus.SUBMITTED, (await DecideAsync(s, "EXPERT")).Status);
        await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("EXPERT"), s.Reviewer), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Fail(Http.PostAsync<object>($"{s.Url}/publish", null, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        // Người đã ghi lượt chuyên môn không ghi luôn lượt bản quyền được.
        var expertView = await Expect(Http.GetAsync<HeritageReviewDto>($"{s.Url}/review", s.Reviewer));
        Assert.Equal((false, true), (expertView.CanReview, expertView.AlreadyReviewed));
        Assert.True((await Expect(Http.GetAsync<HeritageReviewDto>($"{s.Url}/review", s.Copyright))).CanReview);
        var both = await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("COPYRIGHT"), s.Reviewer), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("quản trị khác", both.Message);
        var verified = await DecideAsync(s, "COPYRIGHT");
        Assert.Equal((HeritageReviewStatus.VERIFIED, 2), (verified.Status, verified.Entries.Count));
        Assert.Equal(["Quản trị bản quyền", ApiFactory.ReviewerFullName], verified.Entries.Select(e => e.ReviewerName));
        Assert.Equal(ContentStatus.PUBLISHED, (await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/publish", null, s.Author))).Status);

        var actions = await factory.WithDbAsync(db => db.AuditLogs.Where(l => l.TargetType == "heritages" && l.TargetId == s.Heritage.Id)
            .OrderBy(l => l.Id).Select(l => l.Action).ToListAsync());
        Assert.Equal([AuditAction.HERITAGE_REVIEW_SUBMITTED, AuditAction.HERITAGE_REVIEWED, AuditAction.HERITAGE_REVIEWED, AuditAction.HERITAGE_PUBLISHED], actions);
    }

    [Fact]
    public async Task A_returned_heritage_needs_a_reason_and_a_new_submission_starts_a_new_version()
    {
        var s = await SetupAsync();
        await SubmitAsync(s);
        var noReason = await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("COPYRIGHT", "NEEDS_REVISION"), s.Reviewer), HttpStatusCode.BadRequest, "REQUIRED");
        Assert.True(noReason.Errors!.ContainsKey("reason"));
        Assert.Equal(HeritageReviewStatus.NEEDS_REVISION, (await DecideAsync(s, "COPYRIGHT", "NEEDS_REVISION", "Ảnh thiếu tên tác giả")).Status);
        await Fail(Http.PostAsync<object>($"{s.Url}/publish", null, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        var again = await SubmitAsync(s);
        Assert.Equal((HeritageReviewStatus.SUBMITTED, 2), (again.Status, again.Version));
        Assert.Equal("Ảnh thiếu tên tác giả", Assert.Single(again.Entries).Reason);
    }

    [Fact]
    public async Task Submission_lists_uncredited_media()
    {
        var s = await SetupAsync();
        await factory.WithDbAsync(db => db.Media.Where(m => m.HeritageId == s.Heritage.Id).ExecuteUpdateAsync(u => u.SetProperty(m => m.Credit, (string?)null)));
        var refused = await Fail(Http.PostAsync<object>($"{s.Url}/review/submit", null, s.Author), HttpStatusCode.UnprocessableEntity, "NOT_READY");
        Assert.Contains("ghi công", refused.Message);
    }

    [Fact]
    public async Task Teachers_only_find_heritages_approved_for_their_level_and_a_content_change_asks_for_a_new_review()
    {
        var s = await SetupAsync();
        await Fail(Http.PutAsync<object>($"{s.Url}/teaching-levels", new { levels = new[] { 2 } }, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await VerifiedAsync(s);
        await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/publish", null, s.Author));
        Assert.False(await TeacherFindsAsync(s, 2));

        var approved = await Expect(Http.PutAsync<HeritageReviewDto>($"{s.Url}/teaching-levels", new { levels = new[] { 2 } }, s.Author));
        Assert.Equal([2], approved.TeachingLevels);
        Assert.True(await TeacherFindsAsync(s, 2));
        Assert.False(await TeacherFindsAsync(s, 3));

        await Fail(Http.PostAsync<object>($"{Admin}/heritages/{s.Heritage.Id}/timelines", new { name = "Thời Trần", startYear = 1226, endYear = 1400 }, s.Author),
            HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Equal(HeritageReviewStatus.VERIFIED, (await Expect(Http.GetAsync<HeritageReviewDto>($"{s.Url}/review", s.Author))).Status);
        await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/archive", null, s.Author));
        await _k.AddPhaseAsync(s.Author, s.Heritage.Id, "Thời Trần", 1226, 1400);
        var changed = await Expect(Http.GetAsync<HeritageReviewDto>($"{s.Url}/review", s.Author));
        Assert.Equal((HeritageReviewStatus.OUTDATED, 0), (changed.Status, changed.TeachingLevels.Count));
        Assert.False(await TeacherFindsAsync(s, 2));
        await Fail(Http.PostAsync<object>(s.Url + "/restore", null, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        // Phép dạy của phiên bản cũ không tự có hiệu lực cho phiên bản mới.
        Assert.Equal((HeritageReviewStatus.VERIFIED, 2, 0), await VerifiedAsync(s) is var v ? (v.Status!.Value, v.Version, v.TeachingLevels.Count) : default);
    }

    [Fact]
    public async Task Changing_a_confirmed_event_withdraws_the_confirmation_until_someone_verifies_it_again()
    {
        var s = await SetupAsync();
        await VerifyEventAsync(s);
        object Body(string description, int? sortOrder = null) => new { name = "Dựng chùa", description, startYear = 1049, sortOrder };
        var current = (await Expect(Http.GetAsync<HeritageDetailDto>(s.Url, s.Author))).Timelines.Single().Events.Single();
        await Expect(Http.PutAsync<object>($"{Admin}/events/{s.EventId}", Body(current.Description!, 5), s.Author));
        Assert.Empty((await Expect(Http.GetAsync<HeritageReviewDto>($"{s.Url}/review", s.Author))).PendingEvents);

        await Expect(Http.PutAsync<object>($"{Admin}/events/{s.EventId}", Body("Mô tả khác hẳn bản đã đối chiếu"), s.Author));
        await SubmitAsync(s);
        var refused = await Fail(Http.PostAsync<object>($"{s.Url}/review/decisions", Decision("EXPERT"), s.Reviewer), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("Dựng chùa", refused.Message);
        Assert.Equal([VerificationResult.CONFIRMED, VerificationResult.NEEDS_MORE_SOURCES],
            await factory.WithDbAsync(db => db.EventVerifications.Where(v => v.EventId == s.EventId).OrderBy(v => v.Id).Select(v => v.Result).ToListAsync()));

        await VerifyEventAsync(s);
        await DecideAsync(s, "EXPERT");
    }

    [Fact]
    public async Task A_heritage_published_before_the_process_needs_a_review_once_its_content_changes()
    {
        var s = await SetupAsync();
        await factory.WithDbAsync(db => db.Heritages.Where(h => h.Id == s.Heritage.Id).ExecuteUpdateAsync(u => u.SetProperty(h => h.Status, ContentStatus.PUBLISHED)));
        await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/archive", null, s.Author));
        await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/restore", null, s.Author));
        await Expect(Http.PostAsync<HeritageDetailDto>(s.Url + "/archive", null, s.Author));
        await _k.AddPhaseAsync(s.Author, s.Heritage.Id, "Thời Trần", 1226, 1400);
        await Fail(Http.PostAsync<object>(s.Url + "/restore", null, s.Author), HttpStatusCode.UnprocessableEntity, "BLOCKED");
    }

    [LocalDbFact]
    public async Task The_migration_keeps_heritages_published_before_the_process_usable_for_teaching()
    {
        var name = LocalDb.NewTemporaryName();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(LocalDb.ConnectionString(name)).Options;
        try
        {
            await using var db = new AppDbContext(options, TimeProvider.System);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261222040237_AddEventModel3dFields");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO heritages (name, slug, status, created_at) VALUES (N'Cũ', N'cu', N'PUBLISHED', SYSUTCDATETIME()), (N'Nháp', N'nhap', N'DRAFT', SYSUTCDATETIME());
                """);
            await migrator.MigrateAsync();
            var rows = await db.HeritageTeachingApprovals.Select(a => new { a.Heritage!.Slug, a.Version, a.Level, a.ApprovedBy }).OrderBy(a => a.Level).ToListAsync();
            Assert.Equal([("cu", 0, 1, null), ("cu", 0, 2, null), ("cu", 0, 3, null)], rows.Select(r => (r.Slug, r.Version, (int)r.Level, r.ApprovedBy)));
            Assert.Equal(["cu"], await TeachableHeritages.Query(db, 2, 2).Select(h => h.Slug).ToListAsync());
            Assert.All(await db.Heritages.ToListAsync(), h => Assert.Null(h.ReviewStatus));
        }
        finally
        {
            LocalDb.Drop(name);
        }
    }
}
