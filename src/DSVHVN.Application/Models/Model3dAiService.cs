using System.Text.Json;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Lessons;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Models;

/// <summary>
/// Nghiệp vụ Admin bấm "AI tự dựng 3D": đọc thông tin &amp; ảnh đại diện của di sản, gọi <see cref="IModel3dAiClient"/> sinh JSON <c>custom-scene</c>
/// (tối đa ~35 khối hình học, tốn ít token), kiểm tra hợp lệ, ghi nhật ký <c>ai_generations</c> và trả về cho Admin xem trước trực tiếp trước khi lưu/xuất bản.
/// </summary>
public sealed class Model3dAiService(IAppDbContext db, IModel3dAiClient ai, TimeProvider clock)
{
    private const int MaxPromptLength = 500;
    private const int MaxDescriptionLength = 600;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Generate3dSceneResponse> GenerateAsync(
        Actor actor, long heritageId, Generate3dSceneRequest request, CancellationToken ct)
    {
        if (actor.Role != RoleCode.ADMIN) throw AppException.Forbidden(Messages.Forbidden);

        var heritage = await db.Heritages.AsNoTracking()
            .Where(h => h.Id == heritageId && h.DeletedAt == null)
            .Select(h => new { h.Id, h.Slug, h.Name, h.ShortDescription, h.HeritageType, h.ThumbnailUrl })
            .SingleOrDefaultAsync(ct)
            ?? throw AppException.NotFound(Messages.NotFound("dựng mô hình 3D bằng AI", "di sản"));

        var prompt = request.Prompt?.Trim();
        if (prompt is { Length: > MaxPromptLength })
            throw AppException.Validation("prompt", Messages.Invalid("Mô tả gợi ý", $"tối đa {MaxPromptLength} ký tự"));

        var shortDesc = heritage.ShortDescription?.Trim();
        if (shortDesc is { Length: > MaxDescriptionLength })
            shortDesc = shortDesc[..MaxDescriptionLength];

        var imageUrl = !string.IsNullOrWhiteSpace(request.ImageUrl) ? request.ImageUrl.Trim() : heritage.ThumbnailUrl;
        var correlationId = Guid.NewGuid().ToString("N");
        var startedAt = Now;

        var heritageName = string.IsNullOrWhiteSpace(heritage.Name) ? heritage.Slug ?? "Di sản Việt Nam" : heritage.Name.Trim();

        var record = new AiGeneration
        {
            HeritageId = heritage.Id,
            RequestedBy = actor.UserId,
            TaskType = AiTaskType.MODEL_3D_GENERATION,
            Status = AiTaskStatus.PROCESSING,
            Model = ai.ModelName,
            InputSnapshot = JsonSerializer.Serialize(new
            {
                heritageName,
                heritageType = heritage.HeritageType?.ToString(),
                hasImage = !string.IsNullOrWhiteSpace(imageUrl),
                prompt,
            }),
            Params = JsonSerializer.Serialize(new { maxParts = 35 }),
            CreatedAt = startedAt,
        };
        db.AiGenerations.Add(record);
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await ai.GenerateSceneAsync(
                new AiGenerate3dRequest(heritageName, shortDesc, heritage.HeritageType?.ToString(), imageUrl, prompt, MaxParts: 35),
                correlationId,
                ct);

            if (HeritageModelRules.ExtractThreeJsTemplate(result.SceneConfigJson) is null)
                throw AppException.BusinessRule(Messages.Blocked("dựng mô hình 3D bằng AI", "Cấu hình JSON trả về không hợp lệ."));

            var latencyMs = (int)Math.Max(0, (Now - startedAt).TotalMilliseconds);
            record.Status = AiTaskStatus.SUCCEEDED;
            record.Model = result.Model;
            record.RawOutput = JsonSerializer.Serialize(new
            {
                sceneConfigJson = result.SceneConfigJson,
                inputTokens = result.Usage.InputTokens,
                outputTokens = result.Usage.OutputTokens,
                latencyMs,
                usedFallback = result.UsedFallback,
            });
            record.CompletedAt = Now;
            await db.SaveChangesAsync(ct);

            var note = result.UsedFallback
                ? (string.IsNullOrWhiteSpace(result.FallbackReason)
                    ? "Dịch vụ AI từ xa chưa hỗ trợ sinh 3D Vision nên hệ thống đã tự tổng hợp mô hình khối kiến trúc riêng dựa trên thông tin & mô tả di sản."
                    : $"Không gọi được AI Vision ({result.FallbackReason}) nên hệ thống dùng mô hình dự phòng.")
                : "Đã sinh mô hình 3D riêng bằng AI dựa trên ảnh và thông tin di sản.";

            return new Generate3dSceneResponse(
                record.Id,
                result.SceneConfigJson,
                result.SuggestedTitle,
                result.Model,
                result.Usage.InputTokens,
                result.Usage.OutputTokens,
                result.UsedFallback,
                note);
        }
        catch (Exception ex) when (ex is not AppException && ex is not OperationCanceledException)
        {
            record.Status = AiTaskStatus.FAILED;
            record.ErrorMessage = ex.Message.Length > 400 ? ex.Message[..400] : ex.Message;
            record.CompletedAt = Now;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
