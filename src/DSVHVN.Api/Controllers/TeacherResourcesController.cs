using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Resources;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>Biểu mẫu tải tệp học liệu lên (multipart/form-data).</summary>
public sealed class UploadResourceForm
{
    /// <summary>Ảnh JPG, PNG, WEBP (tối đa 5 MB), âm thanh MP3, M4A, OGG (tối đa 10 MB) hoặc video MP4, WEBM (tối đa 30 MB); xét theo nội dung tệp.</summary>
    public IFormFile? File { get; set; }

    /// <summary>IMAGE, AUDIO hoặc VIDEO; để trống thì máy chủ nhận ra từ nội dung tệp.</summary>
    public LearningResourceType? Type { get; set; }

    /// <summary>Tiêu đề (bắt buộc).</summary>
    public string? Title { get; set; }

    /// <summary>Chữ thay thế, bắt buộc với ảnh.</summary>
    public string? AltText { get; set; }

    /// <summary>Ghi công: tác giả, nguồn của tệp.</summary>
    public string? Credit { get; set; }

    /// <summary>Giây bắt đầu đoạn phát (âm thanh, video).</summary>
    public int? StartSecond { get; set; }

    /// <summary>Giây kết thúc đoạn phát (âm thanh, video).</summary>
    public int? EndSecond { get; set; }

    public UploadResourceRequest ToRequest() => new(Type, Title, AltText, Credit, StartSecond, EndSecond);
}

/// <summary>
/// Khu Giáo viên: học liệu (ảnh, âm thanh, video, mô hình 3D) để gắn vào câu hỏi và phần bài học. Giáo viên chọn nguồn từ di sản đã xuất bản hoặc tải tệp lên;
/// thư viện học liệu gồm học liệu của trường mình và học liệu chung. Chỉ người tạo sửa, xóa; học liệu trong câu hỏi của bài kiểm tra chỉ đọc; xóa là xóa mềm,
/// câu hỏi và phần bài học đã gắn vẫn hiện học liệu cho học sinh. Quản trị trường, học sinh nhận 403.
/// </summary>
[Route("api/v1/teacher")]
[Authorize(Policy = Policies.Teacher)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class TeacherResourcesController(LearningResourceService resources) : ApiControllerBase
{
    private const long UploadRequestLimit = StoredFileRules.MaxVideoBytes + UploadSizeLimitAttribute.FormHeadroom;

    /// <summary>
    /// Nguồn học liệu của một di sản đã xuất bản: ảnh, âm thanh, video của di sản và của các sự kiện trên dòng thời gian (<c>images</c>, <c>audios</c>, <c>videos</c>),
    /// và mô hình 3D đang xuất bản kèm ảnh xem trước (<c>model</c>, null nếu chưa có). 404 khi di sản không tồn tại hoặc chưa xuất bản.
    /// </summary>
    [HttpGet("heritages/{heritageId:long}/resource-sources")]
    [ProducesResponseType<ApiResponse<ResourceSourcesDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ResourceSourcesDto>>> Sources(long heritageId, CancellationToken ct)
        => OkEnvelope(await resources.SourcesAsync(CurrentActor, heritageId, ct));

    /// <summary>
    /// Thư viện học liệu: học liệu chưa xóa của trường và học liệu chung, mới tạo trước. Lọc theo di sản của nguồn (<c>heritageId</c>), loại (<c>type</c>),
    /// của tôi (<c>mine=true</c>), từ khóa trong tiêu đề. Mỗi học liệu kèm số câu hỏi, phần bài học đang gắn và quyền sửa.
    /// </summary>
    [HttpGet("resources")]
    [ProducesResponseType<ApiResponse<ResourcePageDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ResourcePageDto>>> List(
        [FromQuery] long? heritageId, [FromQuery] LearningResourceType? type, [FromQuery] bool? mine, [FromQuery] string? keyword,
        [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
        => OkEnvelope(await resources.ListAsync(CurrentActor, new ResourceListQuery(heritageId, type, mine, keyword, page, pageSize), ct));

    /// <summary>Chi tiết một học liệu của trường hoặc học liệu chung; học liệu của trường khác hoặc đã xóa trả 404.</summary>
    [HttpGet("resources/{resourceId:long}")]
    [ProducesResponseType<ApiResponse<LearningResourceDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<LearningResourceDto>>> Get(long resourceId, CancellationToken ct)
        => OkEnvelope(await resources.GetAsync(CurrentActor, resourceId, ct));

    /// <summary>
    /// Tạo học liệu từ nguồn của di sản: đúng một trong <c>mediaId</c> (ảnh, âm thanh, video; loại theo nguồn) và <c>heritageModelId</c> (mô hình 3D đang xuất bản).
    /// Ảnh và mô hình 3D bắt buộc <c>altText</c>; <c>startSecond</c>, <c>endSecond</c> chỉ cho âm thanh, video (bắt đầu nhỏ hơn kết thúc);
    /// <c>cameraOrbit</c> chỉ cho mô hình 3D (vd <c>45deg 75deg 105%</c>). 400 kèm lỗi theo trường.
    /// </summary>
    [HttpPost("resources")]
    [ProducesResponseType<ApiResponse<LearningResourceDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<LearningResourceDto>>> Create(CreateResourceRequest request, CancellationToken ct)
        => CreatedEnvelope(await resources.CreateAsync(CurrentActor, request, ct), Messages.Success("Tạo học liệu").Text);

    /// <summary>
    /// Tạo học liệu từ tệp tải lên: ảnh JPG, PNG, WEBP tối đa 5 MB (bỏ EXIF, có ảnh thu nhỏ), âm thanh MP3, M4A, OGG tối đa 10 MB, video MP4, WEBM tối đa 30 MB,
    /// nhận dạng bằng nội dung tệp. Mô hình 3D không tải lên được (400). Tệp quá cỡ trả 400 hoặc 413 kèm câu báo ở trường <c>file</c>.
    /// </summary>
    [HttpPost("resources/upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(UploadRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadRequestLimit)]
    [UploadSizeLimit("Tệp học liệu", StoredFileRules.MaxVideoBytes)]
    [ProducesResponseType<ApiResponse<LearningResourceDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<ApiResponse<LearningResourceDto>>> Upload([FromForm] UploadResourceForm form, CancellationToken ct)
        => CreatedEnvelope(
            await resources.UploadAsync(CurrentActor, form.ToRequest(), await FormFiles.ReadAsync(form.File, StoredFileRules.MaxVideoBytes, ct), ct),
            Messages.Success("Tải học liệu lên").Text);

    /// <summary>
    /// Sửa tiêu đề, chữ thay thế, ghi công (chỉ tệp tải lên), đoạn phát, góc nhìn (thay cả các trường). 403 khi không phải người tạo; 422 khi học liệu đang
    /// nằm trong câu hỏi của bài kiểm tra.
    /// </summary>
    [HttpPut("resources/{resourceId:long}")]
    [ProducesResponseType<ApiResponse<LearningResourceDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<LearningResourceDto>>> Update(long resourceId, UpdateResourceRequest request, CancellationToken ct)
        => OkEnvelope(await resources.UpdateAsync(CurrentActor, resourceId, request, ct), Messages.Success("Lưu học liệu").Text);

    /// <summary>
    /// Xóa mềm học liệu của mình: không còn trong thư viện, không gắn mới được; câu hỏi và phần bài học đã gắn vẫn hiện học liệu cho học sinh.
    /// Trả số câu hỏi, phần bài học còn giữ học liệu. 403 khi không phải người tạo.
    /// </summary>
    [HttpDelete("resources/{resourceId:long}")]
    [ProducesResponseType<ApiResponse<DeleteResourceResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<DeleteResourceResultDto>>> Delete(long resourceId, CancellationToken ct)
    {
        var result = await resources.DeleteAsync(CurrentActor, resourceId, ct);
        return OkEnvelope(result, result.Message);
    }
}
