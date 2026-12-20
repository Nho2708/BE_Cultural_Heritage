using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Application.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>
/// Khu Giáo viên: chuyển lớp một học sinh và lên lớp cả lớp. Chỉ giáo viên chủ nhiệm của cả lớp đi lẫn lớp đến làm được; lớp khác trả 404.
/// Tài khoản, mã học sinh, bài làm và tiến độ của các em giữ nguyên.
/// </summary>
[Route("api/v1/teacher/classes/{classId:long}")]
[Authorize(Policy = Policies.Teacher)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
public sealed class TeacherEnrollmentsController(EnrollmentService enrollments) : ApiControllerBase
{
    /// <summary>
    /// Chuyển một em sang lớp khác cùng năm học, cùng khối của trường (khác khối thì 400): ghi danh cũ thành "đã chuyển lớp", ghi danh mới đang học. Lớp đến đủ 60 em, năm học đã đóng
    /// hoặc em đang làm dở bài kiểm tra thì 422.
    /// </summary>
    [HttpPost("students/{studentId:long}/transfer")]
    [ProducesResponseType<ApiResponse<StudentTransferResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<StudentTransferResultDto>>> Transfer(long classId, long studentId, TransferStudentRequest request, CancellationToken ct)
    {
        var result = await enrollments.TransferAsync(CurrentActor, classId, studentId, request, ct);
        return OkEnvelope(result, result.Message);
    }

    /// <summary>
    /// Lên lớp: chuyển các em đang học lớp (hoặc các em trong <c>studentIds</c>) sang lớp của năm học sau, cùng khối hoặc khối trên một bậc. Ghi danh cũ
    /// thành "đã học xong", lớp cũ vẫn xem được kết quả.
    /// </summary>
    [HttpPost("promote")]
    [ProducesResponseType<ApiResponse<ClassPromotionResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ClassPromotionResultDto>>> Promote(long classId, PromoteClassRequest request, CancellationToken ct)
    {
        var result = await enrollments.PromoteAsync(CurrentActor, classId, request, ct);
        return OkEnvelope(result, result.Message);
    }
}

/// <summary>
/// Quản trị trường: các lớp của trường theo năm học (giáo viên chủ nhiệm, sĩ số, giáo viên dạy từng môn), học sinh của một lớp, chuyển lớp và lên lớp.
/// Lớp của trường khác trả 404. Giáo viên và quản trị hệ thống nhận 403.
/// </summary>
[Route("api/v1/org/classes")]
[Authorize(Policy = Policies.OrgAdmin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class OrgClassesController(SchoolClassAdminService classes, EnrollmentService enrollments) : ApiControllerBase
{
    /// <summary>Lớp chưa xóa của trường, lọc theo năm học (<c>schoolYearId</c>); mỗi lớp kèm giáo viên chủ nhiệm, sĩ số và các môn của khối với giáo viên dạy.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<SchoolClassListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<SchoolClassListDto>>> List([FromQuery] long? schoolYearId, CancellationToken ct)
        => OkEnvelope(await classes.ListAsync(CurrentActor, schoolYearId, ct));

    /// <summary>Học sinh đang học lớp (mã, họ tên, trạng thái), dùng khi chọn em để chuyển lớp.</summary>
    [HttpGet("{classId:long}/students")]
    [ProducesResponseType<ApiResponse<SchoolClassStudentListDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SchoolClassStudentListDto>>> Students(long classId, CancellationToken ct)
        => OkEnvelope(await classes.StudentsAsync(CurrentActor, classId, ct));

    /// <summary>Chuyển một em sang lớp khác cùng năm học của trường (như ở khu Giáo viên, không cần là giáo viên chủ nhiệm).</summary>
    [HttpPost("{classId:long}/students/{studentId:long}/transfer")]
    [ProducesResponseType<ApiResponse<StudentTransferResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<StudentTransferResultDto>>> Transfer(long classId, long studentId, TransferStudentRequest request, CancellationToken ct)
    {
        var result = await enrollments.TransferAsync(CurrentActor, classId, studentId, request, ct);
        return OkEnvelope(result, result.Message);
    }

    /// <summary>Lên lớp sang lớp của năm học sau (như ở khu Giáo viên).</summary>
    [HttpPost("{classId:long}/promote")]
    [ProducesResponseType<ApiResponse<ClassPromotionResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ClassPromotionResultDto>>> Promote(long classId, PromoteClassRequest request, CancellationToken ct)
    {
        var result = await enrollments.PromoteAsync(CurrentActor, classId, request, ct);
        return OkEnvelope(result, result.Message);
    }
}

/// <summary>
/// Quản trị trường: phân công giáo viên dạy một môn của khối cho một lớp. Mỗi lớp mỗi môn một giáo viên; giáo viên phải thuộc trường, môn phải là môn của khối
/// của lớp. Năm học đã đóng thì 422. Mọi thay đổi ghi nhật ký thao tác.
/// </summary>
[Route("api/v1/org/teaching-assignments")]
[Authorize(Policy = Policies.OrgAdmin)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
public sealed class OrgTeachingAssignmentsController(SchoolClassAdminService classes) : ApiControllerBase
{
    /// <summary>Phân công giáo viên dạy một môn cho lớp. Lớp đã có giáo viên dạy môn đó thì 409.</summary>
    [HttpPost]
    [ProducesResponseType<ApiResponse<TeachingAssignmentDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TeachingAssignmentDto>>> Create(CreateTeachingAssignmentRequest request, CancellationToken ct)
        => CreatedEnvelope(await classes.CreateAssignmentAsync(CurrentActor, request, ct), Messages.Success("Phân công giáo viên").Text);

    /// <summary>Đổi giáo viên của một phân công.</summary>
    [HttpPut("{id:long}")]
    [ProducesResponseType<ApiResponse<TeachingAssignmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TeachingAssignmentDto>>> Update(long id, UpdateTeachingAssignmentRequest request, CancellationToken ct)
        => OkEnvelope(await classes.UpdateAssignmentAsync(CurrentActor, id, request, ct), Messages.Success("Đổi giáo viên dạy môn").Text);

    /// <summary>Bỏ phân công. Bài đã giao và kết quả của lớp giữ nguyên.</summary>
    [HttpDelete("{id:long}")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<object>>> Delete(long id, CancellationToken ct)
    {
        await classes.DeleteAssignmentAsync(CurrentActor, id, ct);
        return OkEnvelope<object>(null, Messages.Success("Bỏ phân công giáo viên").Text);
    }
}
