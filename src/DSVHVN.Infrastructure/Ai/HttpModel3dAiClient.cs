using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Models;
using DSVHVN.Domain.Rules;
using Microsoft.Extensions.Options;

namespace DSVHVN.Infrastructure.Ai;

/// <summary>
/// Gọi Dịch vụ AI nội bộ (FastAPI + Gemini/Claude Vision) ở <c>POST {Ai:BaseUrl}/v1/generate-3d-scene</c> để nhìn ảnh &amp; mô tả di sản
/// rồi sinh JSON <c>custom-scene</c> cho Three.js. Nếu dịch vụ từ xa chưa có endpoint này (404/405/không kết nối được),
/// tự động fallback sang <see cref="SimulatedModel3dAiClient"/> để Admin vẫn dựng được ngay mà không bị gián đoạn.
/// </summary>
public sealed class HttpModel3dAiClient(HttpClient http, IOptions<AiOptions> options, SimulatedModel3dAiClient fallback) : IModel3dAiClient
{
    public const string GeneratePath = "v1/generate-3d-scene";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() },
    };

    public string ModelName => "remote-3d-vision";

    public async Task<AiGenerate3dResult> GenerateSceneAsync(AiGenerate3dRequest request, string correlationId, CancellationToken ct)
    {
        var settings = options.Value;
        using var message = new HttpRequestMessage(HttpMethod.Post, settings.BaseUrl.TrimEnd('/') + "/" + GeneratePath)
        {
            Content = JsonContent.Create(request, options: Json),
        };
        message.Headers.TryAddWithoutValidation(HttpLessonAiClient.KeyHeader, settings.InternalKey);
        message.Headers.TryAddWithoutValidation(HttpLessonAiClient.CorrelationHeader, correlationId);

        try
        {
            using var response = await http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct);
                var shortErr = err.Length > 140 ? err[..140] : err;
                var fb = await fallback.GenerateSceneAsync(request, correlationId, ct);
                return fb with { FallbackReason = $"HTTP {(int)response.StatusCode}: {shortErr}" };
            }

            var payload = await response.Content.ReadFromJsonAsync<AiGenerate3dResult>(Json, ct);
            if (payload is null || HeritageModelRules.ExtractThreeJsTemplate(payload.SceneConfigJson) is null)
            {
                var fb = await fallback.GenerateSceneAsync(request, correlationId, ct);
                return fb with { FallbackReason = "Phản hồi AI thiếu sceneConfigJson hợp lệ" };
            }

            return payload with { UsedFallback = false, FallbackReason = null };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var fb = await fallback.GenerateSceneAsync(request, correlationId, ct);
            return fb with { FallbackReason = $"{ex.GetType().Name}: {ex.Message}" };
        }
    }
}
