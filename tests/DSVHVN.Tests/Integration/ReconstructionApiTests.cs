using System.Net;
using DSVHVN.Application.Heritages;
using DSVHVN.Application.Models;
using DSVHVN.Application.Reconstructions;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Enums;
using DSVHVN.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static DSVHVN.Tests.Integration.DiscoveryTestKit;
using static DSVHVN.Tests.Integration.HeritageModelTestKit;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Thẩm định sự kiện và hồ sơ dựng mô hình 3D qua HTTP: nguồn đối chiếu phải của chính di sản, lần thẩm định mới nhất thắng, mọi bước chuyển giai đoạn và các lần
/// từ chối, sự kiện của di sản khác, khuôn mẫu kiến trúc, xuất bản giữ một mô hình hiển thị mỗi di sản, tư liệu tải lên, nhật ký thao tác.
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

    private Task<ReconstructionDetailDto> CreateAsync(string admin, long heritageId, ReconstructionMethod method, long[]? events = null, string? templateKey = null) =>
        Expect(Http.PostAsync<ReconstructionDetailDto>(R, new
        {
            heritageId, title = "Dựng lại chùa Một Cột", targetPeriod = "Thời Lý, thế kỷ XI", method, eventIds = events, templateKey,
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
        await Fail(Http.PutAsync<object>($"{R}/{d.Id}/template", new { templateKey = "citadel-gate" }, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");

        await DoneAllStepsAsync(s.Admin, d);
        d = await Post(s.Admin, d.Id, "submit");
        Assert.Equal(ReconstructionStatus.REVIEWING, d.Status);
        await Fail(Http.PostAsync<object>($"{R}/{d.Id}/materials", new { materialType = "TEXT", title = "Bài viết", sourceUrl = "https://example.org/a" }, s.Admin),
            HttpStatusCode.UnprocessableEntity, "BLOCKED");

        // Trả lại cần lý do; trả lại rồi gửi lại.
        await Refuse(s.Admin, d.Id, "return", new { }, HttpStatusCode.BadRequest, "REQUIRED");
        d = await Post(s.Admin, d.Id, "return", new { note = "Mái chưa đúng thời Lý" });
        Assert.Equal((ReconstructionStatus.MODELING, "Mái chưa đúng thời Lý"), (d.Status, d.StatusNote));
        d = await Post(s.Admin, d.Id, "submit");

        // Di sản đã có mô hình khác đang hiển thị: chưa xuất bản được; ẩn mô hình đó thì xuất bản được.
        Assert.Contains("đang hiển thị", (await Refuse(s.Admin, d.Id, "publish")).Message);
        await _k.HideAsync(s.Admin, visible.Id);
        d = await Post(s.Admin, d.Id, "publish");
        Assert.Equal(ReconstructionStatus.PUBLISHED, d.Status);
        Assert.NotNull(d.PublishedAt);
        var models = await _k.ListAsync(s.Admin, s.Heritage.Id);
        var shown = Assert.Single(models, m => m.Status == ContentStatus.PUBLISHED);
        Assert.Equal((draft.Id, (long?)d.Id), (shown.Id, shown.ReconstructionId));
        Assert.Equal(draft.Id, (await _k.VisibleModelAsync(s.Heritage.Slug!)).Id);

        // Đã xuất bản: không xóa, không hủy, không trả lại; sự kiện căn cứ không xóa được.
        await Fail(Http.DeleteAsync<object>($"{R}/{d.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Refuse(s.Admin, d.Id, "cancel");
        await Refuse(s.Admin, d.Id, "return", new { note = "x" });
        var inUse = await Fail(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        Assert.Contains("hồ sơ dựng 3D", inUse.Message);

        // Thẩm định lại không xác nhận: hồ sơ vẫn xuất bản nhưng được đánh dấu cần xem lại.
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.REJECTED, [], note: "Phát hiện văn bia mới");
        d = await Expect(Http.GetAsync<ReconstructionDetailDto>($"{R}/{d.Id}", s.Admin));
        Assert.Equal((ReconstructionStatus.PUBLISHED, 1, true), (d.Status, d.AttentionCount, d.Events.Single().NeedsAttention));
        var list = await Expect(Http.GetAsync<DSVHVN.Application.Common.PagedResult<ReconstructionListItemDto>>(
            $"{R}?heritageId={s.Heritage.Id}&status=PUBLISHED", s.Admin));
        Assert.Equal((d.Id, 1, true), (Assert.Single(list.Items).Id, list.Items[0].AttentionCount, list.Items[0].HasResult));
        Assert.Equal(draft.Id, (await _k.VisibleModelAsync(s.Heritage.Slug!)).Id);

        var logged = await factory.WithDbAsync(db => db.AuditLogs.Where(l => l.TargetType == AuditTargets.Reconstructions && l.TargetId == d.Id)
            .Select(l => l.Action).ToListAsync());
        Assert.Contains(AuditAction.RECONSTRUCTION_CREATED, logged);
        Assert.Equal(5, logged.Count(a => a == AuditAction.RECONSTRUCTION_STATUS_CHANGED));
    }

    // ---- Khuôn mẫu kiến trúc ----

    [Fact]
    public async Task A_template_dossier_validates_the_template_and_publishes_without_a_glb()
    {
        var s = await SetupAsync();
        var templates = await Expect(Http.GetAsync<IReadOnlyList<ReconstructionTemplateDto>>($"{R}/templates", s.Admin));
        Assert.Contains(templates, t => t.Key == "pagoda-tower");
        Assert.Equal(6, templates.Count);

        var bad = await Fail(Http.PostAsync<object>(R, new
        {
            heritageId = s.Heritage.Id, title = "X", targetPeriod = "Thời Lý", method = "FROM_TEMPLATE", templateKey = "lau-dai",
        }, s.Admin), HttpStatusCode.BadRequest, "INVALID");
        Assert.True(bad.Errors!.ContainsKey("templateKey"));
        await Fail(Http.PostAsync<object>(R, new
        {
            heritageId = s.Heritage.Id, title = "X", targetPeriod = "Thời Lý", method = "FROM_PHOTOS", templateKey = "pagoda-tower",
        }, s.Admin), HttpStatusCode.BadRequest, "INVALID");

        var d = await CreateAsync(s.Admin, s.Heritage.Id, ReconstructionMethod.FROM_TEMPLATE, [s.Event.Id]);
        Assert.Equal(["Chọn khuôn mẫu", "Đặt tham số theo tư liệu", "Kiểm hình so với tư liệu"], d.Steps.Select(x => x.Name));
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        await Expect(Http.PostAsync<ReconstructionDetailDto>($"{R}/{d.Id}/materials",
            new { materialType = "DRAWING", title = "Bản vẽ mặt đứng", sourceUrl = "https://example.org/ban-ve" }, s.Admin), HttpStatusCode.Created);
        d = await Post(s.Admin, d.Id, "start-modeling");
        await DoneAllStepsAsync(s.Admin, d);

        Assert.Contains("khuôn mẫu", (await Refuse(s.Admin, d.Id, "submit")).Message);
        var draft = await _k.UploadModelAsync(s.Admin, s.Heritage.Id);
        await Fail(Http.PutAsync<object>($"{R}/{d.Id}/model", new { heritageModelId = draft.Id }, s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        foreach (var (key, parameters, field) in new[] { ("lau-dai", (string?)null, "templateKey"), ("pagoda-tower", "[1,2]", "templateParams"),
                     ("pagoda-tower", "{ chưa đóng", "templateParams") })
        {
            var err = await Fail(Http.PutAsync<object>($"{R}/{d.Id}/template", new { templateKey = key, templateParams = parameters }, s.Admin),
                HttpStatusCode.BadRequest, "INVALID");
            Assert.True(err.Errors!.ContainsKey(field), field);
        }
        d = await Expect(Http.PutAsync<ReconstructionDetailDto>($"{R}/{d.Id}/template",
            new { templateKey = "pagoda-tower", templateParams = "{\"tiers\":5}" }, s.Admin));
        Assert.Equal(("pagoda-tower", "Tháp chùa"), (d.TemplateKey, d.TemplateName));

        d = await Post(s.Admin, d.Id, "submit");
        d = await Post(s.Admin, d.Id, "publish");
        Assert.Equal((ReconstructionStatus.PUBLISHED, (HeritageModelDto?)null, "pagoda-tower"), (d.Status, d.Model, d.TemplateKey));
        Assert.DoesNotContain(await _k.ListAsync(s.Admin, s.Heritage.Id), m => m.Status == ContentStatus.PUBLISHED);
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
        await Fail(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin), HttpStatusCode.UnprocessableEntity, "BLOCKED");
        await Expect(Http.DeleteAsync<object>($"{R}/{d.Id}", s.Admin));
        var (gone, _) = await Http.GetAsync<object>($"{R}/{d.Id}", s.Admin);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId]);
        await Expect(Http.DeleteAsync<object>($"{AdminRoot}/events/{s.Event.Id}", s.Admin));
        Assert.Equal(0, await factory.WithDbAsync(db => db.EventVerifications.CountAsync(v => v.EventId == s.Event.Id)));
    }

    [Fact]
    public async Task Deleting_a_reference_keeps_the_verification_and_its_result()
    {
        var s = await SetupAsync();
        var extra = await Expect(Http.PostAsync<ReferenceDto>($"{AdminRoot}/heritages/{s.Heritage.Id}/references",
            new { title = "Văn bia chùa", url = "https://example.org/van-bia", sourceType = "BOOK" }, s.Admin), HttpStatusCode.Created);
        await VerifyAsync(s.Admin, s.Event.Id, VerificationResult.CONFIRMED, [s.ReferenceId, extra.Id]);
        await Expect(Http.DeleteAsync<object>($"{AdminRoot}/heritage-references/{extra.Id}", s.Admin));
        var history = Assert.Single(await Expect(Http.GetAsync<IReadOnlyList<EventVerificationDto>>($"{AdminRoot}/events/{s.Event.Id}/verifications", s.Admin)));
        Assert.Equal((VerificationResult.CONFIRMED, s.ReferenceId), (history.Result, Assert.Single(history.References).Id));
    }
}
