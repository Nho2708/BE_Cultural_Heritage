using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Reconstructions;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>Biểu mẫu thêm tư liệu kèm tệp (multipart/form-data): tệp <c>file</c> (ảnh JPG, PNG, WEBP tối đa 5 MB hoặc PDF tối đa 10 MB) cùng thông tin tư liệu.</summary>
public sealed class UploadMaterialForm
{
    public IFormFile? File { get; set; }

    /// <summary>MAP, DRAWING, PHOTO hoặc TEXT.</summary>
    public MaterialType? MaterialType { get; set; }

    public string? Title { get; set; }

    /// <summary>Đường dẫn nguồn (tùy chọn khi đã có tệp).</summary>
    public string? SourceUrl { get; set; }

    public string? SourceName { get; set; }

    public string? LicenseName { get; set; }

    public string? Note { get; set; }

    public MaterialRequest ToRequest() => new(MaterialType, Title, SourceUrl, SourceName, LicenseName, Note);
}

/// <summary>
/// Thẩm định sự kiện của dòng thời gian (quản trị hệ thống ghi hộ người thẩm định): trạng thái thẩm định của các sự kiện một di sản, ghi một lần thẩm định, xem lịch sử.
/// </summary>
[Route("api/v1/admin")]
[Authorize(Policy = Policies.Admin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
public sealed class AdminEventVerificationsController(EventVerificationService verifications) : ApiControllerBase
{
    /// <summary>Sự kiện của di sản theo thứ tự dòng thời gian, kèm lần thẩm định mới nhất (<c>latest</c> null là chưa thẩm định), số lần thẩm định, số hồ sơ dựng 3D đang dùng.</summary>
    [HttpGet("heritages/{heritageId:long}/event-verifications")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<HeritageEventVerificationDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<HeritageEventVerificationDto>>>> ListForHeritage(long heritageId, CancellationToken ct)
        => OkEnvelope(await verifications.ListForHeritageAsync(CurrentActor, heritageId, ct));

    /// <summary>Lịch sử thẩm định của sự kiện, mới nhất trước.</summary>
    [HttpGet("events/{eventId:long}/verifications")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<EventVerificationDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EventVerificationDto>>>> History(long eventId, CancellationToken ct)
        => OkEnvelope(await verifications.HistoryAsync(CurrentActor, eventId, ct));

    /// <summary>
    /// Ghi một lần thẩm định: người thẩm định, kết quả (CONFIRMED, REJECTED, NEEDS_MORE_SOURCES), ghi chú (bắt buộc khi không xác nhận), ngày thẩm định (trống là bây giờ),
    /// nguồn đối chiếu (nguồn tham chiếu của chính di sản; bắt buộc ít nhất một khi xác nhận). Không sửa, không xóa; lần mới nhất là trạng thái của sự kiện.
    /// </summary>
    [HttpPost("events/{eventId:long}/verifications")]
    [ProducesResponseType<ApiResponse<EventVerificationDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<EventVerificationDto>>> Create(long eventId, CreateVerificationRequest request, CancellationToken ct)
        => CreatedEnvelope(await verifications.CreateAsync(CurrentActor, eventId, request, ct), Messages.Success("Ghi kết quả thẩm định").Text);
}

/// <summary>
/// Màn hình Dựng mô hình 3D (quản trị hệ thống): hồ sơ dựng 3D của di sản theo ba giai đoạn — thu thập (sự kiện đã xác nhận, tư liệu), dựng (bước, kết quả), duyệt và xuất bản.
/// Mọi thay đổi ghi nhật ký thao tác. Lỗi quy tắc trả 422 kèm lý do.
/// </summary>
[Route("api/v1/admin/reconstructions")]
[Authorize(Policy = Policies.Admin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class AdminReconstructionsController(ReconstructionService reconstructions) : ApiControllerBase
{
    private const long MaterialRequestLimit = ReconstructionRules.MaxPdfBytes + UploadSizeLimitAttribute.FormHeadroom;

    /// <summary>Khuôn mẫu kiến trúc có trong trình dựng 3D của web học tập (cho cách dựng từ khuôn mẫu).</summary>
    [HttpGet("templates")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<ReconstructionTemplateDto>>>(StatusCodes.Status200OK)]
    public ActionResult<ApiResponse<IReadOnlyList<ReconstructionTemplateDto>>> Templates() => OkEnvelope(ReconstructionService.Templates());

    /// <summary>Danh sách hồ sơ (chưa xóa): lọc theo di sản, trạng thái, từ khóa trong tên hồ sơ hoặc tên di sản; mới sửa trước.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<PagedResult<ReconstructionListItemDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconstructionListItemDto>>>> List(
        [FromQuery] long? heritageId, [FromQuery] ReconstructionStatus? status, [FromQuery] string? keyword, [FromQuery] int? page, [FromQuery] int? pageSize,
        CancellationToken ct)
        => OkEnvelope(await reconstructions.ListAsync(CurrentActor, new ReconstructionListQuery(heritageId, status, keyword, page, pageSize), ct));

    /// <summary>Lập hồ sơ ở giai đoạn thu thập; hệ thống tạo sẵn các bước theo cách dựng.</summary>
    [HttpPost]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Create(CreateReconstructionRequest request, CancellationToken ct)
        => CreatedEnvelope(await reconstructions.CreateAsync(CurrentActor, request, ct), Messages.Success("Lập hồ sơ dựng 3D").Text);

    [HttpGet("{id:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Get(long id, CancellationToken ct)
        => OkEnvelope(await reconstructions.GetAsync(CurrentActor, id, ct));

    /// <summary>Sửa tên, thời điểm dựng, ghi chú (thay cả).</summary>
    [HttpPut("{id:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Update(long id, UpdateReconstructionRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.UpdateAsync(CurrentActor, id, request, ct), Messages.Success("Lưu hồ sơ dựng 3D").Text);

    /// <summary>Xóa mềm hồ sơ chưa xuất bản.</summary>
    [HttpDelete("{id:long}")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<object>>> Delete(long id, CancellationToken ct)
    {
        await reconstructions.DeleteAsync(CurrentActor, id, ct);
        return OkEnvelope<object>(null, Messages.Success("Xóa hồ sơ dựng 3D").Text);
    }

    /// <summary>Gắn thêm sự kiện của chính di sản: <c>{ "eventIds": [...] }</c>. Chỉ khi đang thu thập.</summary>
    [HttpPost("{id:long}/events")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> LinkEvents(long id, LinkEventsRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.LinkEventsAsync(CurrentActor, id, request, ct), Messages.Success("Gắn sự kiện").Text);

    [HttpDelete("{id:long}/events/{eventId:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> UnlinkEvent(long id, long eventId, CancellationToken ct)
        => OkEnvelope(await reconstructions.UnlinkEventAsync(CurrentActor, id, eventId, ct), Messages.Success("Gỡ sự kiện").Text);

    /// <summary>Thêm tư liệu bằng đường dẫn nguồn.</summary>
    [HttpPost("{id:long}/materials")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> AddMaterial(long id, MaterialRequest request, CancellationToken ct)
        => CreatedEnvelope(await reconstructions.AddMaterialAsync(CurrentActor, id, request, ct), Messages.Success("Thêm tư liệu").Text);

    /// <summary>Thêm tư liệu kèm tệp: ảnh JPG, PNG, WEBP tối đa 5 MB hoặc PDF tối đa 10 MB, nhận dạng bằng nội dung tệp.</summary>
    [HttpPost("{id:long}/materials/upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaterialRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaterialRequestLimit)]
    [UploadSizeLimit("Tệp tư liệu", ReconstructionRules.MaxPdfBytes)]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> UploadMaterial(long id, [FromForm] UploadMaterialForm form, CancellationToken ct)
        => CreatedEnvelope(
            await reconstructions.UploadMaterialAsync(CurrentActor, id, form.ToRequest(), await FormFiles.ReadAsync(form.File, ReconstructionRules.MaxPdfBytes, ct), ct),
            Messages.Success("Tải tư liệu lên").Text);

    [HttpDelete("{id:long}/materials/{materialId:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> RemoveMaterial(long id, long materialId, CancellationToken ct)
        => OkEnvelope(await reconstructions.RemoveMaterialAsync(CurrentActor, id, materialId, ct), Messages.Success("Gỡ tư liệu").Text);

    [HttpPost("{id:long}/steps")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> AddStep(long id, AddStepRequest request, CancellationToken ct)
        => CreatedEnvelope(await reconstructions.AddStepAsync(CurrentActor, id, request, ct), Messages.Success("Thêm bước dựng").Text);

    /// <summary>Sửa bước (thay cả): tên, trạng thái (TODO, DOING, DONE — chỉ đổi khi đang dựng), ghi chú, ảnh kết quả.</summary>
    [HttpPut("{id:long}/steps/{stepId:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> UpdateStep(long id, long stepId, UpdateStepRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.UpdateStepAsync(CurrentActor, id, stepId, request, ct), Messages.Success("Lưu bước dựng").Text);

    [HttpDelete("{id:long}/steps/{stepId:long}")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> RemoveStep(long id, long stepId, CancellationToken ct)
        => OkEnvelope(await reconstructions.RemoveStepAsync(CurrentActor, id, stepId, ct), Messages.Success("Xóa bước dựng").Text);

    /// <summary>Gắn mô hình 3D bản nháp của cùng di sản làm kết quả (<c>heritageModelId</c> null là gỡ): mô hình Three.js với cách dựng từ khuôn mẫu, tệp <c>.glb</c> với hai cách còn lại.</summary>
    [HttpPut("{id:long}/model")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> AttachModel(long id, AttachModelRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.AttachModelAsync(CurrentActor, id, request, ct), Messages.Success("Lưu kết quả của hồ sơ").Text);

    /// <summary>Kết quả của cách dựng từ khuôn mẫu: cấu hình Three.js và ghi công; tạo mô hình bản nháp của di sản rồi gắn, hoặc sửa mô hình đang gắn.</summary>
    [HttpPut("{id:long}/template")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> SetTemplate(long id, TemplateRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.SetTemplateAsync(CurrentActor, id, request, ct), Messages.Success("Lưu khuôn mẫu").Text);

    /// <summary>Thu thập → đang dựng: cần ít nhất một sự kiện, mọi sự kiện đã xác nhận, ít nhất một tư liệu.</summary>
    [HttpPost("{id:long}/start-modeling")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> StartModeling(long id, CancellationToken ct)
        => OkEnvelope(await reconstructions.StartModelingAsync(CurrentActor, id, ct), Messages.Success("Chuyển sang giai đoạn dựng").Text);

    /// <summary>Đang dựng → chờ duyệt: mọi bước đã xong, có kết quả, sự kiện vẫn được xác nhận.</summary>
    [HttpPost("{id:long}/submit")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Submit(long id, CancellationToken ct)
        => OkEnvelope(await reconstructions.SubmitAsync(CurrentActor, id, ct), Messages.Success("Gửi duyệt hồ sơ").Text);

    /// <summary>Chờ duyệt → đã xuất bản: hiện mô hình kết quả (mỗi di sản một mô hình hiển thị). Người lập hồ sơ không tự xuất bản được (422).</summary>
    [HttpPost("{id:long}/publish")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Publish(long id, CancellationToken ct)
        => OkEnvelope(await reconstructions.PublishAsync(CurrentActor, id, ct), Messages.Success("Xuất bản hồ sơ").Text);

    /// <summary>Chờ duyệt → đang dựng, bắt buộc <c>note</c> (lý do trả lại). Người lập hồ sơ không tự trả lại được (422).</summary>
    [HttpPost("{id:long}/return")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Return(long id, TransitionRequest request, CancellationToken ct)
        => OkEnvelope(await reconstructions.ReturnAsync(CurrentActor, id, request, ct), Messages.Success("Trả lại hồ sơ").Text);

    /// <summary>Hủy hồ sơ chưa xuất bản; <c>note</c> tùy chọn.</summary>
    [HttpPost("{id:long}/cancel")]
    [ProducesResponseType<ApiResponse<ReconstructionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ReconstructionDetailDto>>> Cancel(long id, TransitionRequest? request, CancellationToken ct)
        => OkEnvelope(await reconstructions.CancelAsync(CurrentActor, id, request ?? new TransitionRequest(null), ct), Messages.Success("Hủy hồ sơ").Text);
}
