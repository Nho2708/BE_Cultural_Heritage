using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>
/// Khu Giáo viên: giao bài học cho lớp và kế hoạch dạy học. Bài học viết một lần cho một môn của một khối rồi giao cho nhiều lớp cùng khối, cùng năm học;
/// mỗi lớp được giao có mã bài học riêng, giờ mở và hạn học xong riêng. Bài đã giao nằm trong kế hoạch dạy học (một kế hoạch cho mỗi năm học và môn của khối),
/// xếp theo thứ tự; bài có thể yêu cầu học sinh học xong bài liền trước. Quản trị trường và quản trị hệ thống nhận 403.
/// </summary>
[Authorize(Policy = Policies.Teacher)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
public sealed class TeacherTeachingPlansController(TeachingPlanService plans, StudentNotificationService notifications) : ApiControllerBase
{
    /// <summary>
    /// Giao bài học đã xuất bản (của chính giáo viên) cho một hoặc nhiều lớp (tối đa 60): lớp phải cùng trường, đúng khối của bài, thuộc năm học đang hoạt động
    /// và là lớp giáo viên đang dạy. Bài được thêm vào cuối kế hoạch dạy học của năm học và môn đó (tạo kế hoạch nếu chưa có); mỗi lớp nhận một mã bài học riêng.
    /// Lớp đã được giao bài thì bỏ qua và báo lại. <c>openAt</c>, <c>dueAt</c> tùy chọn, hạn phải sau giờ mở.
    /// </summary>
    [HttpPost("api/v1/teacher/lessons/{lessonId:long}/assignments")]
    [ProducesResponseType<ApiResponse<AssignLessonResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<AssignLessonResultDto>>> Assign(long lessonId, AssignLessonRequest request, CancellationToken ct)
    {
        var result = await plans.AssignAsync(CurrentActor, lessonId, request, ct);
        return OkEnvelope(result, result.Message);
    }

    /// <summary>Các lớp đã được giao bài học (bài của chính giáo viên): mã bài của từng lớp, giờ mở, hạn, số học sinh, số em đã mở bài, giáo viên có quản lý lớp đó không.</summary>
    [HttpGet("api/v1/teacher/lessons/{lessonId:long}/assignments")]
    [ProducesResponseType<ApiResponse<AssignedLessonListDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AssignedLessonListDto>>> ListAssignments(long lessonId, CancellationToken ct)
        => OkEnvelope(await plans.ListAssignmentsAsync(CurrentActor, lessonId, ct));

    /// <summary>Sửa giờ mở và hạn học xong của bài đã giao cho một lớp giáo viên đang dạy (để trống là bỏ giờ mở hoặc hạn).</summary>
    [HttpPut("api/v1/teacher/lesson-assignments/{assignmentId:long}")]
    [ProducesResponseType<ApiResponse<AssignedLessonDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AssignedLessonDto>>> UpdateAssignment(long assignmentId, UpdateAssignedLessonRequest request, CancellationToken ct)
        => OkEnvelope(await plans.UpdateAssignmentAsync(CurrentActor, assignmentId, request, ct), Messages.Success("Lưu giờ mở bài").Text);

    /// <summary>
    /// Rút bài khỏi một lớp: chỉ được khi chưa học sinh nào của lớp mở bài, học xong bài hay làm bài kiểm tra của bài (không thì 422, kết quả của các em giữ nguyên).
    /// Mã bài của lớp hết hiệu lực; bài vẫn trong kế hoạch dạy học.
    /// </summary>
    [HttpDelete("api/v1/teacher/lesson-assignments/{assignmentId:long}")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<object>>> Withdraw(long assignmentId, CancellationToken ct)
    {
        await plans.WithdrawAsync(CurrentActor, assignmentId, ct);
        return OkEnvelope<object>(null, Messages.Success("Rút bài khỏi lớp").Text);
    }

    /// <summary>Gửi thông báo về bài học cho học sinh của đúng lớp đã được giao (lớp giáo viên đang dạy). Lời nhắn tùy chọn, tối đa 500 ký tự.</summary>
    [HttpPost("api/v1/teacher/lesson-assignments/{assignmentId:long}/notify")]
    [ProducesResponseType<ApiResponse<NotifyClassResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<NotifyClassResultDto>>> NotifyAssignment(long assignmentId, NotifyClassRequest request, CancellationToken ct)
    {
        var result = await notifications.NotifyAssignedLessonAsync(CurrentActor, assignmentId, request, ct);
        return OkEnvelope(result, result.Message);
    }

    /// <summary>Kế hoạch dạy học giáo viên liên quan (dạy lớp cùng khối trong năm học, hoặc có bài trong kế hoạch); lọc theo năm học.</summary>
    [HttpGet("api/v1/teacher/teaching-plans")]
    [ProducesResponseType<ApiResponse<TeachingPlanListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<TeachingPlanListDto>>> ListPlans([FromQuery] long? schoolYearId, CancellationToken ct)
        => OkEnvelope(await plans.ListPlansAsync(CurrentActor, schoolYearId, ct));

    /// <summary>
    /// Kế hoạch của một năm học (của trường) và một môn của khối, kể cả khi chưa có bài nào: khi đó <c>id</c> null. Cả hai tham số bắt buộc.
    /// </summary>
    [HttpGet("api/v1/teacher/teaching-plans/find")]
    [ProducesResponseType<ApiResponse<TeachingPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TeachingPlanDto>>> FindPlan([FromQuery] long? schoolYearId, [FromQuery] int? gradeSubjectId, CancellationToken ct)
        => OkEnvelope(await plans.FindPlanAsync(CurrentActor, schoolYearId, gradeSubjectId, ct));

    /// <summary>Chi tiết kế hoạch: các bài theo thứ tự, "phải học xong bài trước", các lớp đã giao từng bài, lớp cùng khối giáo viên đang dạy.</summary>
    [HttpGet("api/v1/teacher/teaching-plans/{planId:long}")]
    [ProducesResponseType<ApiResponse<TeachingPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TeachingPlanDto>>> GetPlan(long planId, CancellationToken ct)
        => OkEnvelope(await plans.GetPlanAsync(CurrentActor, planId, ct));

    /// <summary>Đổi thứ tự bài trong kế hoạch: gửi đủ mọi mục của kế hoạch theo thứ tự mới, mỗi mục một lần.</summary>
    [HttpPut("api/v1/teacher/teaching-plans/{planId:long}/order")]
    [ProducesResponseType<ApiResponse<TeachingPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TeachingPlanDto>>> Reorder(long planId, ReorderTeachingPlanRequest request, CancellationToken ct)
        => OkEnvelope(await plans.ReorderAsync(CurrentActor, planId, request, ct), Messages.Success("Lưu thứ tự bài").Text);

    /// <summary>Bật hoặc tắt "Phải học xong bài trước" cho một bài trong kế hoạch.</summary>
    [HttpPut("api/v1/teacher/planned-lessons/{plannedLessonId:long}")]
    [ProducesResponseType<ApiResponse<TeachingPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TeachingPlanDto>>> UpdatePlannedLesson(long plannedLessonId, UpdatePlannedLessonRequest request, CancellationToken ct)
        => OkEnvelope(await plans.UpdatePlannedLessonAsync(CurrentActor, plannedLessonId, request, ct), Messages.Success("Lưu kế hoạch dạy học").Text);

    /// <summary>Bỏ một bài khỏi kế hoạch: chỉ khi bài không còn giao cho lớp nào (không thì 422).</summary>
    [HttpDelete("api/v1/teacher/planned-lessons/{plannedLessonId:long}")]
    [ProducesResponseType<ApiResponse<TeachingPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TeachingPlanDto>>> RemovePlannedLesson(long plannedLessonId, CancellationToken ct)
        => OkEnvelope(await plans.RemovePlannedLessonAsync(CurrentActor, plannedLessonId, ct), Messages.Success("Bỏ bài khỏi kế hoạch").Text);
}
