using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>
/// Màn hình Năm học của quản trị trường: danh sách, thêm, sửa, đóng, mở lại năm học của trường mình. Năm học của trường khác trả 404.
/// Mọi thay đổi ghi nhật ký thao tác. Giáo viên và quản trị hệ thống nhận 403.
/// </summary>
[Route("api/v1/org/school-years")]
[Authorize(Policy = Policies.OrgAdmin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class OrgSchoolYearsController(SchoolYearService years) : ApiControllerBase
{
    /// <summary>Năm học của trường, mới nhất trước, kèm số lớp chưa xóa; lọc theo trạng thái (<c>status</c> = ACTIVE hoặc CLOSED) nếu có.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<SchoolYearListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<SchoolYearListDto>>> List([FromQuery] SchoolYearStatus? status, CancellationToken ct)
        => OkEnvelope(await years.ListAsync(CurrentActor, status, ct));

    /// <summary>
    /// Thêm năm học đang mở: tên YYYY-YYYY (hai năm liên tiếp), ngày bắt đầu trong năm đầu, ngày kết thúc trong năm sau (bỏ trống thì 05/09 và 31/05).
    /// Tên trùng năm học đã có của trường thì 409.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ApiResponse<SchoolYearDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SchoolYearDto>>> Create(SchoolYearRequest request, CancellationToken ct)
        => CreatedEnvelope(await years.CreateAsync(CurrentActor, request, ct), Messages.Success("Thêm năm học").Text);

    /// <summary>Sửa ngày (bỏ trống thì giữ ngày cũ) và tên. Đổi tên năm học đã có lớp thì 422; tên trùng thì 409.</summary>
    [HttpPut("{id:long}")]
    [ProducesResponseType<ApiResponse<SchoolYearDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<SchoolYearDto>>> Update(long id, SchoolYearRequest request, CancellationToken ct)
        => OkEnvelope(await years.UpdateAsync(CurrentActor, id, request, ct), Messages.Success("Lưu năm học").Text);

    /// <summary>Đóng năm học: không nhận lớp mới, lớp cũ giữ nguyên.</summary>
    [HttpPost("{id:long}/close")]
    [ProducesResponseType<ApiResponse<SchoolYearDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SchoolYearDto>>> Close(long id, CancellationToken ct)
        => OkEnvelope(await years.CloseAsync(CurrentActor, id, ct), Messages.Success("Đóng năm học").Text);

    /// <summary>Mở lại năm học đã đóng.</summary>
    [HttpPost("{id:long}/reopen")]
    [ProducesResponseType<ApiResponse<SchoolYearDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SchoolYearDto>>> Reopen(long id, CancellationToken ct)
        => OkEnvelope(await years.ReopenAsync(CurrentActor, id, ct), Messages.Success("Mở lại năm học").Text);
}

/// <summary>Giáo viên đọc năm học của trường mình để chọn khi tạo, sửa lớp. Quản trị trường, quản trị hệ thống và học sinh nhận 403.</summary>
[Route("api/v1/teacher/school-years")]
[Authorize(Policy = Policies.Teacher)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class TeacherSchoolYearsController(SchoolYearService years) : ApiControllerBase
{
    /// <summary>Năm học của trường, mới nhất trước, kèm số lớp của chính giáo viên; lọc theo trạng thái (<c>status</c> = ACTIVE hoặc CLOSED) nếu có.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<SchoolYearListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<SchoolYearListDto>>> List([FromQuery] SchoolYearStatus? status, CancellationToken ct)
        => OkEnvelope(await years.ListAsync(CurrentActor, status, ct));
}
