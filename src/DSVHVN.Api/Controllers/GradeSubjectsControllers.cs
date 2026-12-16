using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Curriculum;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>
/// Danh mục khối và môn học cho mọi nhân viên đã đăng nhập (quản trị hệ thống, quản trị trường, giáo viên): đủ 12 khối kèm môn của khối.
/// Dùng cho biểu mẫu chọn "Môn học của khối". Học sinh nhận 403.
/// </summary>
[Route("api/v1/grades")]
[Authorize(Policy = Policies.Staff)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class GradesController(GradeSubjectService catalog) : ApiControllerBase
{
    /// <summary>
    /// Khối 1-12, mỗi khối kèm môn của khối (mã môn của khối, mã và tên môn, trạng thái, số chủ đề đang dùng). Mặc định chỉ môn đang dùng;
    /// quản trị hệ thống gửi <c>includeInactive</c> = true để thấy cả môn đã bỏ khỏi khối hoặc đã ngừng dùng.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<GradeCatalogDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<GradeCatalogDto>>> List([FromQuery] bool includeInactive, CancellationToken ct)
        => OkEnvelope(await catalog.GetCatalogAsync(CurrentActor, includeInactive, ct));
}

/// <summary>
/// Màn hình Khối và môn học của quản trị hệ thống, phần môn học: danh sách, thêm, sửa, ngừng dùng, dùng lại. Không xóa môn.
/// Mọi thay đổi ghi nhật ký thao tác. Quản trị trường và giáo viên nhận 403.
/// </summary>
[Route("api/v1/admin/subjects")]
[Authorize(Policy = Policies.Admin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class AdminSubjectsController(GradeSubjectService subjects) : ApiControllerBase
{
    /// <summary>Mọi môn học, kể cả đã ngừng, kèm các khối đang gắn và số chủ đề chương trình.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<AdminSubjectListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminSubjectListDto>>> List(CancellationToken ct)
        => OkEnvelope(await subjects.ListSubjectsAsync(CurrentActor, ct));

    /// <summary>Thêm môn học. Tên trùng môn khác (không phân biệt hoa thường và dấu) thì 409.</summary>
    [HttpPost]
    [ProducesResponseType<ApiResponse<AdminSubjectDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminSubjectDto>>> Create(SubjectRequest request, CancellationToken ct)
        => CreatedEnvelope(await subjects.CreateSubjectAsync(CurrentActor, request, ct), Messages.Success("Thêm môn học").Text);

    /// <summary>Sửa tên và thứ tự của môn học. Tên trùng môn khác thì 409.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<ApiResponse<AdminSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AdminSubjectDto>>> Update(int id, SubjectRequest request, CancellationToken ct)
        => OkEnvelope(await subjects.UpdateSubjectAsync(CurrentActor, id, request, ct), Messages.Success("Lưu môn học").Text);

    /// <summary>Ngừng dùng môn: môn và chủ đề của môn ẩn với giáo viên; dữ liệu cũ giữ nguyên.</summary>
    [HttpPost("{id:int}/deactivate")]
    [ProducesResponseType<ApiResponse<AdminSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AdminSubjectDto>>> Deactivate(int id, CancellationToken ct)
        => OkEnvelope(await subjects.DeactivateSubjectAsync(CurrentActor, id, ct), Messages.Success("Ngừng dùng môn học").Text);

    /// <summary>Dùng lại môn đã ngừng.</summary>
    [HttpPost("{id:int}/activate")]
    [ProducesResponseType<ApiResponse<AdminSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AdminSubjectDto>>> Activate(int id, CancellationToken ct)
        => OkEnvelope(await subjects.ActivateSubjectAsync(CurrentActor, id, ct), Messages.Success("Dùng lại môn học").Text);
}

/// <summary>
/// Màn hình Khối và môn học của quản trị hệ thống, phần gắn môn cho khối: gắn, bỏ, gắn lại. Không xóa liên kết vì chủ đề chương trình trỏ tới.
/// Mọi thay đổi ghi nhật ký thao tác. Quản trị trường và giáo viên nhận 403.
/// </summary>
[Route("api/v1/admin/grade-subjects")]
[Authorize(Policy = Policies.Admin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class AdminGradeSubjectsController(GradeSubjectService links) : ApiControllerBase
{
    /// <summary>
    /// Gắn môn đang dùng cho khối 1-12: chưa có thì tạo (201); đã có nhưng đang bỏ thì gắn lại (200); đang gắn rồi thì 409.
    /// Môn không có thì 404, môn đang ngừng dùng thì 400.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ApiResponse<GradeSubjectDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<GradeSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<GradeSubjectDto>>> Add(GradeSubjectRequest request, CancellationToken ct)
    {
        var (link, created) = await links.AddGradeSubjectAsync(CurrentActor, request, ct);
        var message = Messages.Success("Gắn môn học cho khối").Text;
        return created ? CreatedEnvelope(link, message) : OkEnvelope(link, message);
    }

    /// <summary>Bỏ môn khỏi khối: môn và chủ đề của môn ở khối này ẩn với giáo viên; chủ đề cũ giữ nguyên.</summary>
    [HttpPost("{id:int}/deactivate")]
    [ProducesResponseType<ApiResponse<GradeSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<GradeSubjectDto>>> Deactivate(int id, CancellationToken ct)
        => OkEnvelope(await links.DeactivateGradeSubjectAsync(CurrentActor, id, ct), Messages.Success("Bỏ môn học khỏi khối").Text);

    /// <summary>Gắn lại môn đã bỏ khỏi khối. Môn đang ngừng dùng thì 400.</summary>
    [HttpPost("{id:int}/activate")]
    [ProducesResponseType<ApiResponse<GradeSubjectDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<GradeSubjectDto>>> Activate(int id, CancellationToken ct)
        => OkEnvelope(await links.ActivateGradeSubjectAsync(CurrentActor, id, ct), Messages.Success("Gắn lại môn học cho khối").Text);
}
