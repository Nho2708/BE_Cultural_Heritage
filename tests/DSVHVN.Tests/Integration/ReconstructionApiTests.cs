using System.Net;
using DSVHVN.Application.Discovery;
using DSVHVN.Application.Heritages;
using DSVHVN.Application.Models;
using DSVHVN.Application.Reconstructions;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using DSVHVN.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static DSVHVN.Tests.Integration.DiscoveryTestKit;
using static DSVHVN.Tests.Integration.HeritageModelTestKit;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Thẩm định sự kiện và hồ sơ dựng mô hình 3D qua HTTP: nguồn đối chiếu phải của chính di sản, lần thẩm định mới nhất thắng, mọi bước chuyển giai đoạn và các lần
/// từ chối, sự kiện của di sản khác, khuôn mẫu kiến trúc thành mô hình Three.js, người lập không tự duyệt, xuất bản giữ một mô hình hiển thị mỗi di sản, tư liệu tải lên, nhật ký thao tác.
/// </summary>
public sealed class ReconstructionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string R = AdminRoot + "/reconstructions";
    private readonly HeritageModelTestKit _k = new(factory);
    private HttpClient Http => _k.Http;

    private sealed record Setup(string Admin, HeritageDetailDto Heritage, EventDto Event, long ReferenceId);

    private async Task<Setup> SetupAsync()
    {
        var admin = await _k.AdminAsync();
        var heritage = await _k.PublishedHeritageAsync(admin);
        var phase = await _k.Discovery.AddPhaseAsync(admin, heritage.Id, "Thời Lý", 1009, 1225);
        var item = await _k.Discovery.AddEventAsync(admin, phase.Id, "Dựng chùa", 1049);
        return new Setup(admin, heritage, item, heritage.References.Single().Id);
    }

    private Task<EventVerificationDto> VerifyAsync(string admin, long eventId, VerificationResult result, long[] references, DateTime? at = null, string? note = "Ghi chú") =>
        Expect(Http.PostAsync<EventVerificationDto>($"{AdminRoot}/events/{eventId}/verifications",
            new { reviewerName = "PGS. Nguyễn Văn Sử", result, note, verifiedAt = at, referenceIds = references }, admin), HttpStatusCode.Created);

    private Task<ReconstructionDetailDto> CreateAsync(string admin, long heritageId, ReconstructionMethod method, long[]? events = null) =>
        Expect(Http.PostAsync<ReconstructionDetailDto>(R, new
        {
            heritageId, title = "Dựng lại chùa Một Cột", targetPeriod = "Thời Lý, thế kỷ XI", method, eventIds = events,
        }, admin), HttpStatusCode.Created);

    private Task<ReconstructionDetailDto> Post(string admin, long id, string path, object? body = null) =>
        Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{id}/{path}", body, admin));

    private Task<Envelope<object>> Refuse(string admin, long id, string path, object? body = null, HttpStatusCode status = HttpStatusCode.UnprocessableEntity,
        string code = "BLOCKED") => Fail(Http.PostAsync<object>($"{R}/{id}/{path}", body, admin), status, code);

    private async Task DoneAllStepsAsync(string admin, ReconstructionDetailDto d)
    {
        foreach (var step in d.Steps)
            await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/steps/{step.Id}",
                new { name = step.Name, status = "DONE", note = "Phần mái là phỏng dựng" }, admin));
    }

    // ---- Thẩm định ----

    [Fact]
    public async Task Verification_needs_references_of_the_same_heritage_and_the_latest_result_is_the_event_status()
    {
        var s = await SetupAsync();
        var other = await _k.PublishedHeritageAsync(s.Admin);
        var url = $"{AdminRoot}/events/{s.Event.Id}/verifications";

        var foreign = await Fail(Http.PostAsync<object>(url, new { reviewerName = "A", result = "CONFIRMED", referenceIds = new[] { other.References.Single().Id } }, s.Admin),
            HttpStatusCode.BadRequest, "INVALID");
        Assert.Contains("chính di sản này", foreign.Errors!["referenceIds"]);
        var noSource = await Fail(Http.PostAsync<object>(url, new { reviewerName = "A", result = "CONFIRMED" }, s.Admin), HttpStatusCode.BadRequest, "REQUIRED");
        Assert.True(noSource.Errors!.ContainsKey("referenceIds"));
        var noNote = await Fail(Http.PostAsync<object>(url, new { reviewerName = "A", result = "REJECTED" }, s.Admin), HttpStatusCode.BadRequest, "REQUIRED");
        Assert.True(noNote.Errors!.ContainsKey("note"));
        await Fail(Http.PostAsync<object>(url, new { result = "CONFIRMED", referenceIds = new[] { s.ReferenceId } }, s.Admin), HttpStatusCode.BadRequest, "REQUIRED");
        await Fail(Http.PostAsync<object>(url, new { reviewerName = "A", result = "CONFIRMED", referenceIds = new[] { s.ReferenceId },
            verifiedAt = DateTime.UtcNow.AddDays(2) }, s.Admin), HttpStatusCode.BadRequest, "INVALID");

        // Chưa thẩm định: không có lần mới nhất.
        var before = Assert.Single(await Expect(Http.GetAsync<IReadOnlyList<HeritageEventVerificationDto>>(
            $"{AdminRoot}/heritages/{s.Heritage.Id}/event-verifications", s.Admin)));
        Assert.Null(before.Latest);

        var confirmed = await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId], DateTime.UtcNow.AddDays(-2));
        Assert.Equal(("Đã xác nhận", s.ReferenceId), (confirmed.ResultLabel, Assert.Single(confirmed.References).Id));
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.REJECTED, [], DateTime.UtcNow.AddDays(-1), "Năm dựng chưa khớp với văn bia");
        // Ghi sau nhưng ngày thẩm định sớm hơn: không đè lần mới nhất.
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId], DateTime.UtcNow.AddDays(-5));

        var row = Assert.Single(await Expect(Http.GetAsync<IReadOnlyList<HeritageEventVerificationDto>>(
            $"{AdminRoot}/heritages/{s.Heritage.Id}/event-verifications", s.Admin)));
        Assert.Equal((VerificationResult.REJECTED, 3), (row.Latest!.Result, row.VerificationCount));
        var history = await Expect(Http.GetAsync<IReadOnlyList<EventVerificationDto>>(url, s.Admin));
        Assert.Equal([VerificationResult.REJECTED, VerificationResult.CONFIRMED, VerificationResult.CONFIRMED], history.Select(h => h.Result));
        Assert.Equal(3, await factory.WithDbAsync(db => db.AuditLogs.CountAsync(l => l.Action == AuditAction.EVENT_VERIFIED
            && l.TargetType == AuditTargets.EventVerifications && history.Select(h => h.Id).Contains(l.TargetId!.Value))));

        // Chỉ quản trị hệ thống.
        var (_, orgAdmin) = await _k.Discovery.Api.OrgWithAdminAsync();
        var (forbidden, _) = await Http.GetAsync<object>(url, orgAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var (forbiddenList, _) = await Http.GetAsync<object>(R, orgAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenList.StatusCode);
    }

    // ---- Hồ sơ từ ảnh chụp: đủ vòng đời ----

    [Fact]
    public async Task A_photo_dossier_goes_through_every_stage_and_publishing_keeps_one_visible_model_per_heritage()
    {
        var s = await SetupAsync();
        var other = await _k.PublishedHeritageAsync(s.Admin);
        var otherPhase = await _k.Discovery.AddPhaseAsync(s.Admin, other.Id, "Thời Trần", 1225, 1400);
        var otherEvent = await _k.Discovery.AddEventAsync(s.Admin, otherPhase.Id, "Trùng tu", 1300);

        // Sự kiện của di sản khác bị từ chối.
        var foreign = await Fail(Http.PostAsync<object>(R, new
        {
            heritageId = s.Heritage.Id, title = "X", targetPeriod = "Thời Lý", method = "FROM_PHOTOS", eventIds = new[] { otherEvent.Id },
        }, s.Admin), HttpStatusCode.BadRequest, "INVALID");
        Assert.True(foreign.Errors!.ContainsKey("eventIds"));

        var d = await CreateAsync(s.Admin, s.Heritage.Id, ReconstructionMethod.FROM_PHOTOS, [s.Event.Id]);
        Assert.Equal((ReconstructionStatus.COLLECTING, 5, "Chụp ảnh quanh công trình", "Xuất tệp .glb"),
            (d.Status, d.Steps.Count, d.Steps[0].Name, d.Steps[^1].Name));
        Assert.Equal(2, d.Readiness.StartModeling.Count);   // sự kiện chưa xác nhận, chưa có tư liệu

        // Chưa thẩm định, chưa có tư liệu: chưa sang giai đoạn dựng được; bước không đổi trạng thái khi đang thu thập.
        var blocked = await Refuse(s.Admin, d.Id, "start-modeling");
        Assert.Contains("chưa được thẩm định xác nhận", blocked.Message);
        Assert.Contains("ít nhất một tư liệu", blocked.Message);
        await Fail(Http.PutAsync<object>($"{R}/{d.Id}/steps/{d.Steps[0].Id}", new { name = "Chụp", status = "DONE" }, s.Admin),
            HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Fail(Http.PostAsync<object>($"{R}/{d.Id}/events", new { eventIds = new[] { otherEvent.Id } }, s.Admin), HttpStatusCode.BadRequest, "INVALID");

        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.NEEDS_MORE_SOURCES, [], note: "Cần bản đồ cũ");
        await Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{d.Id}/materials",
            new { materialType = "MAP", title = "Bản đồ Thăng Long 1490", sourceUrl = "https://example.org/ban-do", sourceName = "Thư viện Quốc gia" }, s.Admin),
            HttpStatusCode.Created);
        Assert.Contains("chưa được thẩm định xác nhận", (await Refuse(s.Admin, d.Id, "start-modeling")).Message);
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        d = await Post(s.Admin, d.Id, "start-modeling");
        Assert.Equal(ReconstructionStatus.MODELING, d.Status);

        // Qua thu thập thì không gắn sự kiện mới; đang dựng không gỡ sự kiện cuối, tư liệu cuối.
        var phase2 = await _k.Discovery.AddPhaseAsync(s.Admin, s.Heritage.Id, "Thời Lê", 1428, 1789);
        var later = await _k.Discovery.AddEventAsync(s.Admin, phase2.Id, "Tu bổ", 1700);
        Assert.Contains("đang thu thập", (await Refuse(s.Admin, d.Id, "events", new { eventIds = new[] { later.Id } })).Message);
        await Fail(Http.DeleteAsync<object>($"{R}/{d.Id}/events/{s.Event.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Fail(Http.DeleteAsync<object>($"{R}/{d.Id}/materials/{d.Materials.Single().Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        // Chưa xong bước, chưa có mô hình: chưa gửi duyệt được.
        var notReady = await Refuse(s.Admin, d.Id, "submit");
        Assert.Contains("bước dựng chưa xong", notReady.Message);
        Assert.Contains("gắn mô hình 3D", notReady.Message);

        // Mô hình đang hiển thị hoặc của di sản khác không gắn được; bản nháp của di sản thì được, nhưng không tự hiện ngoài hồ sơ.
        var visible = await _k.UploadModelAsync(s.Admin, s.Heritage.Id, show: true);
        var foreignModel = await _k.UploadModelAsync(s.Admin, other.Id);
        var draft = await _k.UploadModelAsync(s.Admin, s.Heritage.Id);
        foreach (var bad in new[] { visible.Id, foreignModel.Id })
            await Fail(Http.PutAsync<object>($"{R}/{d.Id}/model", new { heritageModelId = bad }, s.Admin), HttpStatusCode.BadRequest, "INVALID");
        d = await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/model", new { heritageModelId = draft.Id }, s.Admin));
        Assert.Equal(draft.Id, d.Model!.Id);
        await Fail(Http.PostAsync<object>($"{AdminRoot}/models/{draft.Id}/show", null, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Fail(Http.PutAsync<object>($"{R}/{d.Id}/template", new { sceneConfigJson = "{\"template\":\"citadel-gate\"}", author = "Nhóm", license = "Mô hình nhóm tự dựng" }, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        await DoneAllStepsAsync(s.Admin, d);
        d = await Post(s.Admin, d.Id, "submit");
        Assert.Equal((ReconstructionStatus.REVIEWING, false, (long?)null), (d.Status, d.CanReview, d.ReviewedBy));
        await Fail(Http.PostAsync<object>($"{R}/{d.Id}/materials", new { materialType = "TEXT", title = "Bài viết", sourceUrl = "https://example.org/a" }, s.Admin),
            HttpStatusCode.UnprocessableEntity, "BLOCKED");

        // Người lập hồ sơ không tự trả lại, không tự xuất bản; quản trị hệ thống khác thì được.
        var reviewer = await _k.Discovery.Api.ReviewerTokenAsync();
        foreach (var (path, body) in new (string, object?)[] { ("return", new { note = "Tự trả" }), ("publish", null) })
        {
            var refused = await Refuse(s.Admin, d.Id, path, body);
            Assert.Equal("Người lập hồ sơ không được tự duyệt. Cần một quản trị hệ thống khác duyệt.", refused.Message);
        }
        Assert.True((await Expect(Http.GetAsync<ReconstructionDetailDto>($"{R}/{d.Id}", reviewer))).CanReview);

        // Trả lại cần lý do; ghi người trả lại; gửi lại vẫn giữ quyết định gần nhất.
        await Refuse(reviewer, d.Id, "return", new { }, HttpStatusCode.BadRequest, "REQUIRED");
        d = await Post(reviewer, d.Id, "return", new { note = "Mái chưa đúng thời Lý" });
        Assert.Equal((ReconstructionStatus.MODELING, "Mái chưa đúng thời Lý"), (d.Status, d.StatusNote));
        var returnedAt = d.ReviewedAt;
        Assert.Equal((ApiFactory.ReviewerFullName, true), (d.ReviewerName, returnedAt is not null && d.ReviewedBy is not null));
        d = await Post(s.Admin, d.Id, "submit");
        Assert.Equal((ReconstructionStatus.REVIEWING, returnedAt), (d.Status, d.ReviewedAt));

        // Di sản đã có mô hình khác đang hiển thị: chưa xuất bản được; ẩn mô hình đó thì xuất bản được.
        Assert.Contains("đang hiển thị", (await Refuse(reviewer, d.Id, "publish")).Message);
        await _k.HideAsync(s.Admin, visible.Id);
        d = await Post(reviewer, d.Id, "publish");
        Assert.Equal(ReconstructionStatus.PUBLISHED, d.Status);
        Assert.NotNull(d.PublishedAt);
        Assert.Equal((ApiFactory.ReviewerFullName, d.PublishedAt), (d.ReviewerName, d.ReviewedAt));
        var models = await _k.ListAsync(s.Admin, s.Heritage.Id);
        var shown = Assert.Single(models, m => m.Status == ContentStatus.PUBLISHED);
        Assert.Equal((draft.Id, (long?)d.Id), (shown.Id, shown.ReconstructionId));
        Assert.Equal(draft.Id, (await _k.VisibleModelAsync(s.Heritage.Slug!)).Id);

        // Đã xuất bản: không xóa, không hủy, không trả lại; sự kiện căn cứ không xóa được.
        await Fail(Http.DeleteAsync<object>($"{R}/{d.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Refuse(s.Admin, d.Id, "cancel");
        await Refuse(s.Admin, d.Id, "return", new { note = "x" });
        var inUse = await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Fail(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED"));
        Assert.Contains("hồ sơ dựng 3D", inUse.Message);

        // Thẩm định lại không xác nhận: hồ sơ vẫn xuất bản nhưng được đánh dấu cần xem lại.
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.REJECTED, [], note: "Phát hiện văn bia mới");
        d = await Expect(Http.GetAsync<ReconstructionDetailDto>($"{R}/{d.Id}", s.Admin));
        Assert.Equal((ReconstructionStatus.PUBLISHED, 1, true), (d.Status, d.AttentionCount, d.Events.Single().NeedsAttention));
        var list = await Expect(Http.GetAsync<DSVHVN.Application.Common.PagedResult<ReconstructionListItemDto>>(
            $"{R}?heritageId={s.Heritage.Id}&status=PUBLISHED", s.Admin));
        Assert.Equal((d.Id, 1, true), (Assert.Single(list.Items).Id, list.Items[0].AttentionCount, list.Items[0].HasResult));
        Assert.Equal((d.ReviewedBy, ApiFactory.ReviewerFullName, d.ReviewedAt), (list.Items[0].ReviewedBy, list.Items[0].ReviewerName, list.Items[0].ReviewedAt));
        Assert.Equal(draft.Id, (await _k.VisibleModelAsync(s.Heritage.Slug!)).Id);

        var logged = await factory.WithDbAsync(db => db.AuditLogs.Where(l => l.TargetType == AuditTargets.Reconstructions && l.TargetId == d.Id)
            .Select(l => l.Action).ToListAsync());
        Assert.Contains(AuditAction.RECONSTRUCTION_CREATED, logged);
        Assert.Equal(5, logged.Count(a => a == AuditAction.RECONSTRUCTION_STATUS_CHANGED));
    }

    // ---- Khuôn mẫu kiến trúc ----

    [Fact]
    public async Task A_template_dossier_creates_one_threejs_draft_and_publishing_shows_it_like_any_other_model()
    {
        var s = await SetupAsync();
        var reviewer = await _k.Discovery.Api.ReviewerTokenAsync();
        var templates = await Expect(Http.GetAsync<IReadOnlyList<ReconstructionTemplateDto>>($"{R}/templates", s.Admin));
        Assert.Equal(HeritageModelRules.ThreeJsTemplates, templates.ToDictionary(t => t.Key, t => t.Name));

        var d = await CreateAsync(s.Admin, s.Heritage.Id, ReconstructionMethod.FROM_TEMPLATE, [s.Event.Id]);
        Assert.Equal(["Chọn khuôn mẫu", "Đặt tham số theo tư liệu", "Kiểm hình so với tư liệu"], d.Steps.Select(x => x.Name));
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        await Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{d.Id}/materials",
            new { materialType = "DRAWING", title = "Bản vẽ mặt đứng", sourceUrl = "https://example.org/ban-ve" }, s.Admin), HttpStatusCode.Created);
        d = await Post(s.Admin, d.Id, "start-modeling");
        await DoneAllStepsAsync(s.Admin, d);
        Assert.Contains("khuôn mẫu", (await Refuse(s.Admin, d.Id, "submit")).Message);

        // Cấu hình và ghi công kiểm như tab Mô hình 3D; lỗi thì không để lại mô hình nào.
        var template = $"{R}/{d.Id}/template";
        object Body(string? scene, string? title = null, string? author = "Nhóm DiViet", string? license = "Mô hình nhóm tự dựng") =>
            new { sceneConfigJson = scene, title, author, license };
        foreach (var (body, field, code) in new[]
        {
            (Body(null), "sceneConfigJson", "REQUIRED"), (Body("{\"template\":\"lau-dai\"}"), "sceneConfigJson", "INVALID"),
            (Body("[1,2]"), "sceneConfigJson", "INVALID"), (Body("{ chưa đóng"), "sceneConfigJson", "INVALID"),
            (Body("{\"template\":\"pagoda-tower\"}", author: null), "author", "REQUIRED"),
            (Body("{\"template\":\"pagoda-tower\"}", license: "Không rõ"), "license", "INVALID"),
        })
        {
            var err = await Fail(Http.PutAsync<object>(template, body, s.Admin), HttpStatusCode.BadRequest, code);
            Assert.True(err.Errors!.ContainsKey(field), field);
        }
        Assert.Empty(await _k.ListAsync(s.Admin, s.Heritage.Id));

        // Lần đầu tạo mô hình bản nháp, lần sau sửa chính mô hình đó.
        d = await Expect(Http.PutAsync<ReconstructionDetailDto>(template, Body("{\"template\":\"pagoda-tower\",\"tiers\":5}"), s.Admin));
        var first = d.Model!;
        Assert.Equal((ModelFormat.THREEJS, ContentStatus.DRAFT, d.Title, "threejs://pagoda-tower", "Nhóm DiViet"),
            (first.FileFormat, first.Status, first.Title, first.FileUrl, first.Author));
        Assert.Contains("\"tiers\":5", first.SceneConfigJson);
        Assert.Null(first.ReconstructionId);
        d = await Expect(Http.PutAsync<ReconstructionDetailDto>(template, Body("{\"template\":\"pagoda-tower\",\"tiers\":7}", "Tháp bảy tầng"), s.Admin));
        Assert.Equal((first.Id, "Tháp bảy tầng"), (d.Model!.Id, d.Model.Title));
        Assert.Contains("\"tiers\":7", d.Model.SceneConfigJson);
        Assert.Equal(first.Id, Assert.Single(await _k.ListAsync(s.Admin, s.Heritage.Id)).Id);
        await Fail(Http.PostAsync<object>($"{AdminRoot}/models/{first.Id}/show", null, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        d = await Post(s.Admin, d.Id, "submit");
        d = await Post(reviewer, d.Id, "publish");
        Assert.Equal((ReconstructionStatus.PUBLISHED, ContentStatus.PUBLISHED, (long?)d.Id, ApiFactory.ReviewerFullName),
            (d.Status, d.Model!.Status, d.Model.ReconstructionId, d.ReviewerName));
        var shown = await _k.VisibleModelAsync(s.Heritage.Slug!);
        Assert.Equal((first.Id, ModelFormat.THREEJS, d.Model.SceneConfigJson), (shown.Id, shown.FileFormat, shown.SceneConfigJson));

        // Dòng thời gian: sự kiện căn cứ đã xác nhận xem được mô hình; sự kiện khác, hoặc khi mô hình đã ẩn, thì không.
        var unrelated = await _k.Discovery.AddEventAsync(s.Admin, s.Event.TimelineId, "Trùng tu chùa", 1105);
        await VerifyAsync(s.Admin, unrelated.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        async Task<Dictionary<long, string?>> ScenesAsync() =>
            (await Expect(Http.GetAsync<PublicTimelineDto>($"/api/v1/public/heritages/{s.Heritage.Slug}/timeline")))
            .Phases.SelectMany(p => p.Events).ToDictionary(e => e.Id, e => e.Model3dConfigJson);
        var scenes = await ScenesAsync();
        Assert.Equal((d.Model.SceneConfigJson, null), (scenes[s.Event.Id], scenes[unrelated.Id]));
        await _k.HideAsync(s.Admin, first.Id);
        Assert.Null((await ScenesAsync())[s.Event.Id]);
    }

    [Fact]
    public async Task A_threejs_model_the_team_built_cannot_be_shown_without_a_reviewed_dossier()
    {
        var s = await SetupAsync();
        object Body(bool show) => new
        {
            title = "Tháp chùa", fileFormat = "THREEJS", sceneConfigJson = "{\"template\":\"pagoda-tower\"}", author = "Nhóm DiViet", license = "Mô hình nhóm tự dựng", show,
        };
        var root = $"{AdminRoot}/heritages/{s.Heritage.Id}/models";
        var refused = await Fail(Http.PostAsync<object>(root, Body(true), s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("hồ sơ dựng 3D", refused.Message);
        Assert.Empty(await _k.ListAsync(s.Admin, s.Heritage.Id));

        var draft = await Expect(Http.PostAsync<HeritageModelDto>(root, Body(false), s.Admin), HttpStatusCode.Created);
        await Fail(Http.PostAsync<object>($"{AdminRoot}/models/{draft.Id}/show", null, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        // Tệp .glb có nguồn và giấy phép của người khác không phải mô hình nhóm tự dựng: vẫn hiện thẳng được.
        var glb = await _k.UploadModelAsync(s.Admin, s.Heritage.Id);
        await _k.ShowAsync(s.Admin, glb.Id);
    }

    // ---- Khóa mô hình theo giai đoạn hồ sơ ----

    private const string WaitingForReview = "Mô hình đang chờ duyệt trong hồ sơ dựng 3D. Trả lại hồ sơ rồi mới sửa.";

    /// <summary>Hồ sơ đang dựng, đủ điều kiện gửi duyệt, có mô hình kết quả.</summary>
    private async Task<ReconstructionDetailDto> ReadyDossierAsync(Setup s, ReconstructionMethod method)
    {
        var d = await CreateAsync(s.Admin, s.Heritage.Id, method, [s.Event.Id]);
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        await Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{d.Id}/materials",
            new { materialType = "DRAWING", title = "Bản vẽ", sourceUrl = "https://example.org/ban-ve" }, s.Admin), HttpStatusCode.Created);
        d = await Post(s.Admin, d.Id, "start-modeling");
        await DoneAllStepsAsync(s.Admin, d);
        return method == ReconstructionMethod.FROM_TEMPLATE
            ? await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/template",
                new { sceneConfigJson = "{\"template\":\"pagoda-tower\",\"tiers\":5}", author = "Nhóm DiViet", license = "Mô hình nhóm tự dựng" }, s.Admin))
            : await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/model",
                new { heritageModelId = (await _k.UploadModelAsync(s.Admin, s.Heritage.Id)).Id }, s.Admin));
    }

    private static object Edit(string title, string? scene = null, string? file = null) => new
    {
        title, author = "Nhóm DiViet", license = "Mô hình nhóm tự dựng", sourceUrl = "https://example.org/nguon", posterUrl = "https://example.org/anh.jpg", sortOrder = 3,
        fileFormat = scene is null ? "GLB" : "THREEJS", sceneConfigJson = scene, fileUrl = file,
    };

    private async Task RefuseEdit(string token, long modelId, object body, string message) =>
        Assert.Contains(message, (await Fail(Http.PutAsync<object>($"{AdminRoot}/models/{modelId}", body, token), HttpStatusCode.UnprocessableEntity, "BLOCKED")).Message);

    [Fact]
    public async Task A_threejs_model_is_locked_while_its_dossier_waits_and_keeps_its_approved_content_afterwards()
    {
        var s = await SetupAsync();
        var reviewer = await _k.Discovery.Api.ReviewerTokenAsync();
        var d = await ReadyDossierAsync(s, ReconstructionMethod.FROM_TEMPLATE);
        var id = d.Model!.Id;
        var url = $"{AdminRoot}/models/{id}";
        const string Seven = "{\"template\":\"pagoda-tower\",\"tiers\":7}";

        // Đang dựng: sửa ở tab Mô hình 3D được; danh sách cho biết hồ sơ dù hồ sơ chưa xuất bản.
        await Expect(Http.PutAsync<HeritageModelDto>(url, Edit("Tháp sáu tầng", "{\"template\":\"pagoda-tower\",\"tiers\":6}"), s.Admin));
        var listed = Assert.Single(await _k.ListAsync(s.Admin, s.Heritage.Id));
        Assert.Equal((new ModelDossierDto(d.Id, d.Title, ReconstructionStatus.MODELING), (long?)null), (listed.Dossier, listed.ReconstructionId));

        // Chờ duyệt: không ai sửa, gỡ được, kể cả người duyệt; tuyến của hồ sơ cũng khóa.
        d = await Post(s.Admin, d.Id, "submit");
        Assert.Equal(ReconstructionStatus.REVIEWING, d.Model!.Dossier!.Status);
        foreach (var token in new[] { s.Admin, reviewer })
        {
            await RefuseEdit(token, id, Edit("Tên khác"), WaitingForReview);
            await RefuseEdit(token, id, Edit("Tháp bảy tầng", Seven), WaitingForReview);
            Assert.Equal(WaitingForReview, (await Fail(Http.DeleteAsync<object>(url, token), HttpStatusCode.UnprocessableEntity, "BLOCKED")).Message);
            await Fail(Http.PutAsync<object>($"{R}/{d.Id}/template", new { sceneConfigJson = Seven, author = "Nhóm", license = "Mô hình nhóm tự dựng" }, token),
                HttpStatusCode.UnprocessableEntity, "BLOCKED");
            await Fail(Http.PutAsync<object>($"{R}/{d.Id}/model", new { heritageModelId = (long?)null }, token), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        }

        // Trả lại thì sửa được, gửi lại rồi xuất bản.
        await Post(reviewer, d.Id, "return", new { note = "Cần năm tầng" });
        await Expect(Http.PutAsync<HeritageModelDto>(url, Edit("Tháp năm tầng", "{\"template\":\"pagoda-tower\",\"tiers\":5}"), s.Admin));
        await Post(s.Admin, d.Id, "submit");
        d = await Post(reviewer, d.Id, "publish");

        // Đã xuất bản: nội dung 3D giữ nguyên bản đã duyệt; thông tin, ghi công, thứ tự vẫn sửa được, gửi kèm đúng cấu hình cũ cũng được.
        await RefuseEdit(s.Admin, id, Edit("Tháp bảy tầng", Seven), "hồ sơ dựng 3D mới");
        Assert.Contains("\"tiers\":5", (await _k.VisibleModelAsync(s.Heritage.Slug!)).SceneConfigJson);
        foreach (var scene in new[] { null, "{ \"tiers\": 5, \"template\": \"pagoda-tower\" }" })
        {
            var edited = await Expect(Http.PutAsync<HeritageModelDto>(url, Edit("Tháp Bảo Nghiêm", scene), s.Admin));
            Assert.Equal(("Tháp Bảo Nghiêm", 3, "https://example.org/anh.jpg", d.Model!.SceneConfigJson, ReconstructionStatus.PUBLISHED),
                (edited.Title, edited.SortOrder, edited.PosterUrl, edited.SceneConfigJson, edited.Dossier!.Status));
        }
        foreach (var path in new[] { "template", "model" })
            await Fail(Http.PutAsync<object>($"{R}/{d.Id}/{path}", new { sceneConfigJson = Seven, author = "Nhóm", license = "Mô hình nhóm tự dựng" }, s.Admin),
                HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Equal(ContentStatus.ARCHIVED, (await _k.HideAsync(s.Admin, id)).Status);
        await RefuseEdit(s.Admin, id, Edit("Tháp bảy tầng", Seven), "hồ sơ dựng 3D mới");   // ẩn rồi vẫn khóa, vì hiện lại không qua duyệt
        Assert.Equal(ContentStatus.PUBLISHED, (await _k.ShowAsync(s.Admin, id)).Status);
    }

    [Fact]
    public async Task A_glb_model_of_a_dossier_keeps_its_file_while_waiting_and_after_publishing()
    {
        var s = await SetupAsync();
        var reviewer = await _k.Discovery.Api.ReviewerTokenAsync();
        var d = await ReadyDossierAsync(s, ReconstructionMethod.FROM_PHOTOS);
        var (id, file) = (d.Model!.Id, d.Model.FileUrl);
        var other = (await _k.StoreAsync(s.Admin)).Url;
        Task<Envelope<object>> Replace() => Fail(_k.UploadAsync<object>(HttpMethod.Put, $"{AdminRoot}/models/{id}/file", s.Admin, FileSamples.Glb()),
            HttpStatusCode.UnprocessableEntity, "BLOCKED");

        await Post(s.Admin, d.Id, "submit");
        await RefuseEdit(s.Admin, id, Edit("Tên khác", file: other), WaitingForReview);
        Assert.Equal(WaitingForReview, (await Replace()).Message);

        await Post(reviewer, d.Id, "publish");
        await RefuseEdit(s.Admin, id, Edit("Tên khác", file: other), "hồ sơ dựng 3D mới");
        Assert.Contains("hồ sơ dựng 3D mới", (await Replace()).Message);
        var edited = await Expect(Http.PutAsync<HeritageModelDto>($"{AdminRoot}/models/{id}", Edit("Chùa Một Cột", file: file), s.Admin));
        Assert.Equal(("Chùa Một Cột", file), (edited.Title, edited.FileUrl));
        Assert.Equal(file, (await _k.VisibleModelAsync(s.Heritage.Slug!)).FileUrl);
    }

    [Fact]
    public async Task Cancelling_the_dossier_unlocks_its_draft_model()
    {
        var s = await SetupAsync();
        var d = await ReadyDossierAsync(s, ReconstructionMethod.FROM_PHOTOS);
        await Post(s.Admin, d.Id, "submit");
        d = await Post(s.Admin, d.Id, "cancel", new { note = "Không làm nữa" });
        Assert.Null(Assert.Single(await _k.ListAsync(s.Admin, s.Heritage.Id)).Dossier);
        await Expect(Http.PutAsync<HeritageModelDto>($"{AdminRoot}/models/{d.Model!.Id}", Edit("Bản nháp dùng lại"), s.Admin));
    }

    [Fact]
    public async Task An_existing_model_can_be_attached_only_when_its_format_fits_the_method()
    {
        var s = await SetupAsync();
        var glb = await _k.UploadModelAsync(s.Admin, s.Heritage.Id);
        var scene = await Expect(Http.PostAsync<HeritageModelDto>($"{AdminRoot}/heritages/{s.Heritage.Id}/models", new
        {
            title = "Tháp chùa", fileFormat = "THREEJS", sceneConfigJson = "{\"template\":\"pagoda-tower\"}", author = "Nhóm DiViet", license = "Mô hình nhóm tự dựng",
        }, s.Admin), HttpStatusCode.Created);

        foreach (var (method, good, bad, reason) in new[]
        {
            (ReconstructionMethod.FROM_TEMPLATE, scene.Id, glb.Id, "Three.js"),
            (ReconstructionMethod.FROM_PHOTOS, glb.Id, scene.Id, ".glb"),
        })
        {
            var d = await CreateAsync(s.Admin, s.Heritage.Id, method);
            var err = await Fail(Http.PutAsync<object>($"{R}/{d.Id}/model", new { heritageModelId = bad }, s.Admin), HttpStatusCode.BadRequest, "INVALID");
            Assert.Contains(reason, err.Errors!["heritageModelId"]);
            d = await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/model", new { heritageModelId = good }, s.Admin));
            Assert.Equal(good, d.Model!.Id);
        }
    }

    // ---- Hủy, xóa, tư liệu tải lên ----

    [Fact]
    public async Task Cancelling_and_deleting_free_the_events_and_uploaded_materials_are_checked_by_content()
    {
        var s = await SetupAsync();
        var d = await CreateAsync(s.Admin, s.Heritage.Id, ReconstructionMethod.FROM_DRAWINGS, [s.Event.Id]);
        Assert.Equal(6, d.Steps.Count);

        // Tư liệu: PDF và ảnh nhận ra bằng nội dung; tệp giả PDF bị từ chối; tệp hoặc đường dẫn nguồn ít nhất một.
        var fields = new Dictionary<string, string> { ["materialType"] = "DRAWING", ["title"] = "Bản vẽ khảo cổ" };
        var pdf = "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
        var (pdfRes, pdfBody) = await _k.UploadAsync<ReconstructionDetailDto>(HttpMethod.Post, $"{R}/{d.Id}/materials/upload", s.Admin, pdf, fields, "ban-ve.pdf");
        Assert.Equal(HttpStatusCode.Created, pdfRes.StatusCode);
        var pdfMaterial = Assert.Single(pdfBody.Data!.Materials);
        Assert.True(pdfMaterial.IsPdf);
        Assert.Matches(@"/files/tu-lieu/[0-9a-f]{32}\.pdf$", pdfMaterial.FileUrl);
        using (var anonymous = factory.CreateClient())
        {
            var served = await anonymous.GetAsync(pdfMaterial.FileUrl);
            Assert.Equal(("application/pdf", pdf.Length), (served.Content.Headers.ContentType!.MediaType, (await served.Content.ReadAsByteArrayAsync()).Length));
        }
        var (imgRes, imgBody) = await _k.UploadAsync<ReconstructionDetailDto>(HttpMethod.Post, $"{R}/{d.Id}/materials/upload", s.Admin,
            FileSamples.Png(), new Dictionary<string, string> { ["materialType"] = "PHOTO", ["title"] = "Ảnh cũ" }, "anh.pdf");
        Assert.Equal(HttpStatusCode.Created, imgRes.StatusCode);
        var photo = imgBody.Data!.Materials.Single(m => m.MaterialType == MaterialType.PHOTO);
        Assert.False(photo.IsPdf);
        Assert.NotNull(photo.PreviewUrl);
        var (fakeRes, fakeBody) = await _k.UploadAsync<object>(HttpMethod.Post, $"{R}/{d.Id}/materials/upload", s.Admin,
            "không phải PDF"u8.ToArray(), fields, "gia.pdf");
        Assert.Equal((HttpStatusCode.BadRequest, true), (fakeRes.StatusCode, fakeBody.Errors!.ContainsKey("file")));
        await Fail(Http.PostAsync<object>($"{R}/{d.Id}/materials", new { materialType = "TEXT", title = "Thiếu nguồn" }, s.Admin),
            HttpStatusCode.BadRequest, "REQUIRED");
        await Fail(Http.PostAsync<object>($"{R}/{d.Id}/materials", new { materialType = "TEXT", title = "Nguồn lạ", sourceUrl = "ftp://x" }, s.Admin),
            HttpStatusCode.BadRequest, "INVALID");

        // Bước: thêm, xóa khi đang thu thập.
        d = await Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{d.Id}/steps", new { name = "Đối chiếu với ảnh cũ" }, s.Admin), HttpStatusCode.Created);
        Assert.Equal((7, 7), (d.Steps.Count, d.Steps[^1].SortOrder));
        d = await Expect(Http.DeleteAsync<ReconstructionDetailDto>($"{R}/{d.Id}/steps/{d.Steps[^1].Id}", s.Admin));
        Assert.Equal(6, d.Steps.Count);

        // Hủy, hủy lại thì từ chối; hồ sơ hủy không sửa được; xóa được; xóa rồi thì sự kiện xóa được (lịch sử thẩm định đi theo).
        d = await Post(s.Admin, d.Id, "cancel", new { note = "Thiếu tư liệu" });
        Assert.Equal((ReconstructionStatus.CANCELLED, "Thiếu tư liệu"), (d.Status, d.StatusNote));
        await Refuse(s.Admin, d.Id, "cancel");
        await Refuse(s.Admin, d.Id, "start-modeling");
        await Fail(Http.PutAsync<object>($"{R}/{d.Id}", new { title = "Y", targetPeriod = "Z" }, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Fail(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED"));
        await Expect(Http.DeleteAsync<object>($"{R}/{d.Id}", s.Admin));
        var (gone, _) = await Http.GetAsync<object>($"{R}/{d.Id}", s.Admin);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Expect(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.EventVerifications.CountAsync(v => v.EventId == s.Event.Id)));
    }

    [Fact]
    public async Task Deleting_a_reference_keeps_the_verification_and_its_result()
    {
        var s = await SetupAsync();
        var extra = await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Expect(Http.PostAsync<ReferenceDto>($"{AdminRoot}/heritages/{s.Heritage.Id}/references",
            new { title = "Văn bia chùa", url = "https://example.org/van-bia", sourceType = "BOOK" }, s.Admin), HttpStatusCode.Created));
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId, extra.Id]);
        await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Expect(Http.DeleteAsync<object>($"{AdminRoot}/heritage-references/{extra.Id}", s.Admin)));
        var history = Assert.Single(await Expect(Http.GetAsync<IReadOnlyList<EventVerificationDto>>($"{AdminRoot}/events/{s.Event.Id}/verifications", s.Admin)));
        Assert.Equal((VerificationResult.CONFIRMED, s.ReferenceId), (history.Result, Assert.Single(history.References).Id));
    }
}
