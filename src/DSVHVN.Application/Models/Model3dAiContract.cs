using DSVHVN.Application.Lessons;

namespace DSVHVN.Application.Models;

/// <summary>Yêu cầu gửi sang Dịch vụ AI nội bộ để sinh cấu hình JSON Three.js (<c>custom-scene</c>) từ tên, mô tả, ảnh đại diện và gợi ý của Admin.</summary>
public sealed record AiGenerate3dRequest(
    string HeritageName,
    string? ShortDescription,
    string? HeritageType,
    string? ImageUrl,
    string? UserPrompt,
    int MaxParts = 35);

/// <summary>Kết quả AI trả về: chuỗi JSON hợp lệ có <c>template: "custom-scene"</c> (hoặc template có sẵn) cùng tên mô hình và số token sử dụng.</summary>
public sealed record AiGenerate3dResult(
    string SceneConfigJson,
    string SuggestedTitle,
    string Model,
    AiUsage Usage,
    bool UsedFallback = false,
    string? FallbackReason = null);

/// <summary>Cổng gọi Dịch vụ AI để sinh mô hình 3D Three.js (bản thật gọi FastAPI/Gemini Vision; bản dự phòng tự tổng hợp hình khối theo di sản).</summary>
public interface IModel3dAiClient
{
    string ModelName { get; }
    Task<AiGenerate3dResult> GenerateSceneAsync(AiGenerate3dRequest request, string correlationId, CancellationToken ct);
}

/// <summary>Dữ liệu Admin gửi lên <c>POST /api/v1/admin/heritages/{heritageId}/models/generate-3d</c>.</summary>
public sealed record Generate3dSceneRequest(string? Prompt, string? ImageUrl = null);

/// <summary>Phản hồi trả về cho hộp thoại Dựng bằng Three.js trong Web Quản trị.</summary>
public sealed record Generate3dSceneResponse(
    long GenerationId,
    string SceneConfigJson,
    string SuggestedTitle,
    string Model,
    int PromptTokens,
    int CompletionTokens,
    bool UsedFallback,
    string Note);
