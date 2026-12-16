using DSVHVN.Api.Common;
using DSVHVN.Api.Security;
using DSVHVN.Application.Common;
using DSVHVN.Application.Quizzes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DSVHVN.Api.Controllers;

/// <summary>
/// Khu Giáo viên: đợt kiểm tra của từng lớp của một bài kiểm tra (mỗi lớp được giao bài học một đợt, có giờ mở, giờ đóng và mã bài kiểm tra riêng).
/// Bài kiểm tra không phải của giáo viên trả 404. Đóng mọi lớp cùng lúc dùng chức năng đóng bài kiểm tra.
/// </summary>
[Authorize(Policy = Policies.Teacher)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
public sealed class TeacherQuizSessionsController(QuizSessionService sessions) : ApiControllerBase
{
    /// <summary>Các đợt của bài kiểm tra: lớp, mã, giờ mở, giờ đóng, trạng thái, số em đã nộp và đang làm.</summary>
    [HttpGet("api/v1/teacher/quizzes/{quizId:long}/sessions")]
    [ProducesResponseType<ApiResponse<QuizSessionListDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<QuizSessionListDto>>> List(long quizId, CancellationToken ct)
        => OkEnvelope(await sessions.ListAsync(CurrentActor, quizId, ct));

    /// <summary>
    /// Đặt giờ mở, giờ đóng cho một lớp. Bài đã phát hành ở cấp 2, 3 phải có đủ hai giờ, giờ đóng sau hiện tại; lớp đã có em làm bài thì không đổi giờ mở.
    /// Đợt đã đóng hoặc bài đã đóng thì 422.
    /// </summary>
    [HttpPut("api/v1/teacher/quiz-sessions/{sessionId:long}")]
    [ProducesResponseType<ApiResponse<QuizSessionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<QuizSessionDto>>> Update(long sessionId, UpdateQuizSessionRequest request, CancellationToken ct)
        => OkEnvelope(await sessions.UpdateAsync(CurrentActor, sessionId, request, ct), Messages.Success("Đặt giờ bài kiểm tra cho lớp").Text);

    /// <summary>
    /// Đóng bài kiểm tra của một lớp (không mở lại): lượt đang làm của lớp được tự nộp ở trạng thái hết giờ. Lớp cuối cùng đóng thì bài kiểm tra thành Đã đóng.
    /// </summary>
    [HttpPost("api/v1/teacher/quiz-sessions/{sessionId:long}/close")]
    [ProducesResponseType<ApiResponse<CloseQuizSessionResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<CloseQuizSessionResultDto>>> Close(long sessionId, CancellationToken ct)
    {
        var result = await sessions.CloseAsync(CurrentActor, sessionId, ct);
        return OkEnvelope(result, result.Message);
    }
}
