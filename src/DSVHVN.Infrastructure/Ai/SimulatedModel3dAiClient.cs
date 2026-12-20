using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using DSVHVN.Application.Lessons;
using DSVHVN.Application.Models;

namespace DSVHVN.Infrastructure.Ai;

/// <summary>
/// Bộ tổng hợp <c>custom-scene</c> JSON thông minh phía máy chủ (dùng khi <c>Ai:Mode = Simulated</c> hoặc khi Dịch vụ AI Python từ xa chưa có endpoint
/// <c>/v1/generate-3d-scene</c>). Phân tích tên, mô tả di sản và gợi ý tiếng Việt của Admin để dựng danh sách khối hình học 3D riêng biệt
/// (không lặp lại cùng một template cứng cho các di sản khác nhau).
/// </summary>
public sealed class SimulatedModel3dAiClient : IModel3dAiClient
{
    public const string Name = "simulated-3d-architect";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public string ModelName => Name;

    public Task<AiGenerate3dResult> GenerateSceneAsync(AiGenerate3dRequest request, string correlationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var text = Normalize($"{request.HeritageName} {request.ShortDescription} {request.UserPrompt}");
        var (skyColor, detailLabel, toggleLabels, fullCam, detailCam, parts) = BuildParts(request.HeritageName, text, request.HeritageType);

        var config = new
        {
            template = "custom-scene",
            title = request.HeritageName.Trim(),
            detailLabel,
            toggleLayer = toggleLabels,
            camera = new
            {
                full = new { position = fullCam.Pos, target = fullCam.Target },
                detail = new { position = detailCam.Pos, target = detailCam.Target },
            },
            @params = new
            {
                skyColor,
                primaryColor = "#c8a962",
                secondaryColor = "#7a4b32",
                roofColor = "#9e3b24",
                accentColor = "#d4af37",
                parts,
            },
        };

        var json = JsonSerializer.Serialize(config, Json);
        var inputTokens = Math.Max(120, text.Length / 4);
        var outputTokens = Math.Max(200, json.Length / 4);

        return Task.FromResult(new AiGenerate3dResult(
            json,
            request.HeritageName.Trim(),
            Name,
            new AiUsage(inputTokens, outputTokens),
            UsedFallback: true));
    }

    private sealed record Cam(double[] Pos, double[] Target);

    private static (string Sky, string DetailLabel, object Toggle, Cam Full, Cam Detail, List<object> Parts)
        BuildParts(string title, string text, string? heritageType)
    {
        // 1. Chùa Cổ Lễ (tháp Cửu Phẩm Liên Hoa 9 tầng trên lưng rùa + cổng vòm Gothic vàng cổ)
        if (text.Contains("co le") || text.Contains("cuu pham"))
        {
            var parts = new List<object>
            {
                Part("cylinder", "lake", [0, -0.1, 0], [7.2, 7.5, 0.16, 48], "#3a6e64", "water", opacity: 0.88, layer: "toggle"),
                Part("cylinder", "island", [0, 0.1, 0], [4.0, 4.3, 0.35, 32], "#98968a", "stone"),
                Part("cylinder", "courtyard", [0, 0.32, 0], [3.6, 3.8, 0.1, 32], "#9e5a44", "courtyard"),
                // Rùa đá đội tháp Cửu Phẩm
                Part("sphere", "tortoise-shell", [0, 0.56, 0], [1.15, 20, 14], "#626a63", "stone", scale: [1.0, 0.42, 1.25]),
                Part("sphere", "tortoise-head", [0, 0.56, 1.48], [0.24, 14, 12], "#626a63", "stone", scale: [0.9, 0.78, 1.3]),
                // 9 tầng tháp bát giác Cửu Phẩm Liên Hoa vàng cổ
            };
            double y = 0.88;
            for (int i = 0; i < 9; i++)
            {
                var r = Math.Round(1.08 - i * 0.08, 2);
                var h = Math.Round(0.46 - i * 0.02, 2);
                parts.Add(Part("cylinder", $"tier-{i + 1}", [0, Math.Round(y + h / 2, 2), 0], [Math.Round(r * 0.94, 2), r, h, 8], "#c8a762", "brick"));
                parts.Add(Part("roof", $"eave-{i + 1}", [0, Math.Round(y + h + 0.06, 2), 0], [Math.Round(r * 0.85, 2), Math.Round(r * 1.24, 2), 0.16, 8], "#a6452b", "roofTile"));
                y += h + 0.12;
            }
            parts.Add(Part("cone", "spire", [0, Math.Round(y + 0.48, 2), 0], [0.22, 0.96, 12], "#d8b44a", "gold"));
            // Mặt tiền cổng vòm Gothic đặc trưng của Chùa Cổ Lễ phía trước
            parts.Add(Part("box", "gothic-gate", [0, 1.25, 3.3], [3.6, 1.9, 0.45], "#cbb17a", "stone", layer: "toggle"));
            parts.Add(Part("arch", "gothic-arch-center", [0, 0.35, 3.56], [1.1, 1.55, 0.16], "#3b2c20", "plain", layer: "toggle"));
            parts.Add(Part("arch", "gothic-arch-left", [-1.1, 0.35, 3.56], [0.68, 1.1, 0.16], "#3b2c20", "plain", layer: "toggle"));
            parts.Add(Part("arch", "gothic-arch-right", [1.1, 0.35, 3.56], [0.68, 1.1, 0.16], "#3b2c20", "plain", layer: "toggle"));
            parts.Add(Part("roof", "gate-gable", [0, 2.55, 3.3], [0.2, 2.1, 0.85, 4], "#9d3a24", "roofTile", layer: "toggle"));
            return ("#eef2f0", "Cận cảnh tháp Cửu Phẩm", new { hide = "Ẩn hồ & cổng Gothic", show = "Hiện hồ & cổng Gothic" },
                new Cam([7.8, 5.2, 9.6], [0, 2.9, 0.2]), new Cam([2.8, 3.4, 4.8], [0, 2.8, 0]), parts);
        }

        // 2. Chùa Một Cột (trụ đá duy nhất trên hồ sen)
        if (text.Contains("mot cot") || text.Contains("dien huu"))
        {
            var parts = new List<object>
            {
                Part("cylinder", "lotus-pond", [0, -0.1, 0], [6.8, 7.0, 0.18, 48], "#2f6e62", "water", opacity: 0.9, layer: "toggle"),
                Part("cylinder", "pillar-base", [0, 0.2, 0], [0.95, 1.25, 0.5, 16], "#7d827c", "stone"),
                Part("cylinder", "stone-pillar", [0, 1.25, 0], [0.46, 0.52, 1.9, 20], "#8d918b", "stone"),
                Part("roof", "lotus-bracket", [0, 2.38, 0], [1.75, 0.56, 0.55, 8], "#5d3522", "wood"),
                Part("box", "sanctuary", [0, 3.1, 0], [2.6, 1.25, 2.6], "#8c1d18", "wood"),
                Part("arch", "door", [0, 2.48, 1.32], [0.85, 0.95, 0.12], "#2b160d", "plain"),
                Part("roof", "lower-roof", [0, 3.92, 0], [1.3, 2.75, 0.82, 4], "#a23c24", "roofTile"),
                Part("roof", "upper-roof", [0, 4.62, 0], [0.18, 1.75, 0.72, 4], "#93341f", "roofTile"),
                Part("sphere", "finial", [0, 5.05, 0], [0.16, 14, 12], "#d4af37", "gold"),
                Part("box", "stair-deck", [0, 2.42, 2.2], [1.1, 0.18, 1.8], "#8d918b", "stone", layer: "toggle"),
                Part("box", "stair-ramp", [0, 1.25, 3.8], [1.0, 0.22, 2.9], "#8d918b", "stone", rot: [0.68, 0, 0], layer: "toggle"),
            };
            return ("#ebf2f0", "Cận cảnh đài sen", new { hide = "Ẩn hồ sen & cầu thang", show = "Hiện hồ sen & cầu thang" },
                new Cam([6.6, 4.2, 8.0], [0, 2.6, 0]), new Cam([2.8, 3.2, 4.2], [0, 3.0, 0]), parts);
        }

        // 3. Cầu ngói / Cầu cổ
        if (text.Contains("cau ") || text.Contains("cau ngoi") || text.Contains("bridge"))
        {
            var parts = new List<object>
            {
                Part("box", "river", [0, -0.1, 0], [12.0, 0.18, 6.4], "#2f746f", "water", opacity: 0.88, layer: "toggle"),
                Part("box", "deck", [0, 1.05, 0], [7.8, 0.28, 2.4], "#5d3522", "wood"),
                Part("cylinder", "pier-l", [-2.2, 0.45, 0], [0.45, 0.55, 1.1, 12], "#8c8f88", "stone"),
                Part("cylinder", "pier-r", [2.2, 0.45, 0], [0.45, 0.55, 1.1, 12], "#8c8f88", "stone"),
                Part("box", "abutment-l", [-4.4, 0.55, 0], [1.6, 1.25, 3.0], "#94978f", "stone"),
                Part("box", "abutment-r", [4.4, 0.55, 0], [1.6, 1.25, 3.0], "#94978f", "stone"),
                Part("box", "roof", [0, 2.8, 0], [8.2, 0.9, 3.1], "#a23c24", "roofTile"),
                Part("box", "ridge", [0, 3.35, 0], [8.1, 0.18, 0.22], "#cfc2af", "stone"),
            };
            foreach (var x in new[] { -3.0, -1.5, 0.0, 1.5, 3.0 })
            {
                parts.Add(Part("cylinder", $"col-f-{x}", [x, 1.85, 0.95], [0.09, 0.1, 1.4, 10], "#8c1d18", "wood"));
                parts.Add(Part("cylinder", $"col-b-{x}", [x, 1.85, -0.95], [0.09, 0.1, 1.4, 10], "#8c1d18", "wood"));
            }
            return ("#eef2f3", "Cận cảnh mái ngói", new { hide = "Ẩn dòng sông", show = "Hiện dòng sông" },
                new Cam([7.2, 4.2, 8.6], [0, 1.7, 0]), new Cam([3.5, 2.6, 4.5], [0, 1.8, 0]), parts);
        }

        // 4. Di sản thiên nhiên / hang động / vịnh đảo (chỉ khớp khi là từ chính xác, tránh nhầm "đồng"/"đông" thành "động"!)
        if (heritageType == "NATURAL"
            || text.Contains("vinh ha long") || text.Contains("hang dong") || text.Contains("phong nha")
            || text.Contains("thien cung") || text.Contains("son doong") || text.Contains("tam coc")
            || text.Contains("trang an"))
        {
            var parts = new List<object>
            {
                Part("cylinder", "sea", [0, -0.1, 0], [8.0, 8.2, 0.18, 48], "#256e78", "water", opacity: 0.9, layer: "toggle"),
                Part("cone", "peak-main", [0, 1.9, -0.4], [2.4, 3.8, 9], "#4e7048", "grass"),
                Part("cone", "peak-left", [-2.4, 1.35, 0.6], [1.65, 2.7, 8], "#587a50", "grass"),
                Part("cone", "peak-right", [2.5, 1.55, 0.2], [1.85, 3.1, 8], "#466642", "grass"),
                Part("cylinder", "cliff-base", [0, 0.25, -0.3], [2.55, 2.8, 0.65, 12], "#7a7e78", "stone"),
                Part("cylinder", "cliff-l", [-2.4, 0.2, 0.6], [1.75, 1.95, 0.55, 10], "#80847d", "stone"),
                Part("cylinder", "cliff-r", [2.5, 0.2, 0.2], [1.95, 2.2, 0.6, 10], "#757972", "stone"),
                Part("arch", "cave-mouth", [0, 0.1, 1.95], [1.45, 1.2, 0.7], "#1d2729", "plain"),
            };
            return ("#e7f2f5", "Cận cảnh vòm hang", new { hide = "Ẩn mặt nước", show = "Hiện mặt nước" },
                new Cam([7.5, 4.4, 9.2], [0, 1.6, 0]), new Cam([1.5, 1.6, 5.2], [0, 1.0, 1.2]), parts);
        }

        // 5. Chùa / Tháp khác (tự đổi số tầng 3–7 và tông màu dựa trên tên & mô tả)
        if (text.Contains("chua ") || text.Contains("thap ") || text.Contains("pagoda"))
        {
            var isGold = text.Contains("vang") || text.Contains("dong");
            var isBrick = text.Contains("cham") || text.Contains("gach") || text.Contains("do");
            var tierCount = text.Contains("chín") || text.Contains("9 tang") ? 7 : text.Contains("bay") || text.Contains("7 tang") ? 6 : 5;
            var bodyColor = isGold ? "#c7a454" : isBrick ? "#9e462b" : "#9c998f";
            var roofColor = isBrick ? "#7a301c" : "#8f3822";
            var matKind = isBrick ? "brick" : "stone";

            var parts = new List<object>
            {
                Part("cylinder", "courtyard", [0, -0.08, 0], [5.8, 6.0, 0.16, 40], "#9b5a44", "courtyard", layer: "toggle"),
                Part("cylinder", "base-1", [0, 0.22, 0], [2.2, 2.45, 0.44, 8], "#7f8079", "stone"),
                Part("cylinder", "base-2", [0, 0.6, 0], [1.8, 2.0, 0.34, 8], "#96958d", "stone"),
            };
            double y = 0.77;
            for (int i = 0; i < tierCount; i++)
            {
                var ratio = 1.0 - i * 0.11;
                var r = Math.Round(1.18 * ratio, 2);
                var h = Math.Round(0.72 * (1.0 - i * 0.06), 2);
                parts.Add(Part("cylinder", $"tier-{i + 1}", [0, Math.Round(y + h / 2, 2), 0], [Math.Round(r * 0.94, 2), r, h, 8], bodyColor, matKind));
                parts.Add(Part("roof", $"roof-{i + 1}", [0, Math.Round(y + h + 0.11, 2), 0], [Math.Round(r * 0.72, 2), Math.Round(r * 1.38, 2), 0.26, 8], roofColor, "roofTile"));
                y += h + 0.2;
            }
            parts.Add(Part("cone", "crown", [0, Math.Round(y + 0.45, 2), 0], [0.28, 0.9, 14], "#d4af37", "gold"));
            return ("#f3efe7", "Cận cảnh đỉnh tháp", new { hide = "Ẩn sân gạch", show = "Hiện sân gạch" },
                new Cam([6.4, 4.4, 7.8], [0, Math.Round(y / 2, 2), 0]), new Cam([2.5, Math.Round(y * 0.78, 2), 3.6], [0, Math.Round(y * 0.75, 2), 0]), parts);
        }

        // 6. Mặc định: Kiến trúc đình / đền / nhà cổ riêng theo màu sắc suy ra từ mô tả
        var wallColor = text.Contains("vang") ? "#d1b069" : text.Contains("da ") ? "#8b9088" : "#6a3a24";
        var hallParts = new List<object>
        {
            Part("cylinder", "courtyard", [0, -0.08, 0], [6.4, 6.7, 0.16, 40], "#9c5a44", "courtyard", layer: "toggle"),
            Part("box", "plinth", [0, 0.22, 0], [6.0, 0.44, 4.2], "#8f928b", "stone"),
            Part("box", "hall", [0, 1.4, -0.15], [4.8, 1.92, 2.8], wallColor, text.Contains("da ") ? "stone" : "wood"),
            Part("arch", "entrance", [0, 0.46, 1.3], [1.25, 1.35, 0.22], "#2b1910", "plain"),
            Part("box", "plaque", [0, 2.08, 1.32], [1.5, 0.42, 0.08], "#d4af37", "gold"),
            Part("roof", "main-roof", [0, 3.05, 0], [1.4, 4.2, 1.48, 4], "#a23c24", "roofTile", scale: [1.18, 1.0, 0.85]),
            Part("box", "ridge", [0, 3.85, 0], [2.9, 0.18, 0.18], "#c9baa5", "stone"),
            Part("sphere", "sun", [0, 4.1, 0], [0.16, 14, 12], "#d4af37", "gold"),
        };
        foreach (var cx in new[] { -2.2, -0.75, 0.75, 2.2 })
            hallParts.Add(Part("cylinder", $"pillar-{cx}", [cx, 1.4, 1.55], [0.12, 0.14, 1.92, 12], "#8c1d18", "wood"));

        return ("#f4ede2", "Cận cảnh mặt tiền", new { hide = "Ẩn sân gạch", show = "Hiện sân gạch" },
            new Cam([7.2, 4.2, 8.4], [0, 2.0, 0]), new Cam([2.2, 2.0, 4.8], [0, 1.6, 0]), hallParts);
    }

    private static object Part(
        string type, string name, double[] pos, double[] size, string color, string mat,
        double[]? rot = null, double[]? scale = null, double? opacity = null, string? layer = null) => new
        {
            type,
            name,
            pos,
            size,
            color,
            mat,
            rot,
            scale,
            opacity,
            layer,
        };

    private static string Normalize(string raw)
    {
        var lower = raw.ToLowerInvariant().Replace('đ', 'd');
        var decomposed = lower.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return sb.ToString();
    }
}
