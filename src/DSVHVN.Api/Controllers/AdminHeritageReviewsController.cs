using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Heritages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>Thẩm định nội dung và cấp phép giảng dạy di sản: tab Thẩm định của Biên tập di sản. Danh sách chờ là danh sách di sản lọc <c>reviewStatus=SUBMITTED</c>.</summary>
[Route("api/v1/admin/heritages/{id:long}")]
[Authorize(Policy = Policies.Admin)]
[ProducesResponseType<ApiResponse<HeritageReviewDto>>(StatusCodes.Status200OK)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
public sealed class AdminHeritageReviewsController(HeritageReviewService reviews) : ApiControllerBase
{
    /// <summary>Hồ sơ thẩm định: trạng thái, phiên bản, điều còn thiếu để nộp, sự kiện chưa thẩm định, các lượt thẩm định, cấp học được dạy.</summary>
    [HttpGet("review")]
    public async Task<ActionResult<ApiResponse<HeritageReviewDto>>> Get(long id, CancellationToken ct)
        => OkEnvelope(await reviews.GetAsync(CurrentActor, id, ct));

    /// <summary>Nộp thẩm định; thiếu điều kiện thì 422 NOT_READY kèm danh sách còn thiếu.</summary>
    [HttpPost("review/submit")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<HeritageReviewDto>>> Submit(long id, CancellationToken ct)
        => OkEnvelope(await reviews.SubmitAsync(CurrentActor, id, ct), Messages.Success("Nộp thẩm định di sản").Text);

    /// <summary>Ghi kết quả một lượt thẩm định (EXPERT hoặc COPYRIGHT). Người nộp không tự thẩm định; yêu cầu sửa và từ chối phải có lý do.</summary>
    [HttpPost("review/decisions")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<HeritageReviewDto>>> Review(long id, HeritageReviewRequest request, CancellationToken ct)
        => OkEnvelope(await reviews.ReviewAsync(CurrentActor, id, request, ct), Messages.Success("Ghi kết quả thẩm định").Text);

    /// <summary>Chọn cấp học (1, 2, 3) được dùng di sản để dạy; chỉ khi đã đạt thẩm định. Danh sách trống là thu hồi.</summary>
    [HttpPut("teaching-levels")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<HeritageReviewDto>>> SetTeachingLevels(long id, TeachingLevelsRequest request, CancellationToken ct)
        => OkEnvelope(await reviews.SetTeachingLevelsAsync(CurrentActor, id, request, ct), Messages.Success("Cấp phép giảng dạy").Text);
}
