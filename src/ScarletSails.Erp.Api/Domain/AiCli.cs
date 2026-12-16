using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// AI trên máy người dùng qua CLI (248): loại CLI, mô hình, đổi hội thoại dạng khối sang một tin nhắn chữ, đọc kết quả CLI.
/// CLI chạy không công cụ; công cụ tra số liệu vẫn chạy trên máy chủ với đúng quyền người hỏi — mô hình chỉ đề nghị gọi bằng JSON
/// <c>{"tool":"tên","input":{…}}</c>, đủ thông tin thì trả <c>{"answer":"…"}</c>.
/// </summary>
public static partial class AiCli
{
    public const string Claude = "claude", Codex = "codex";
    public static readonly string[] Engines = [Claude, Codex];
    public static readonly string[] ClaudeModels = ["sonnet", "haiku", "opus"];
    /// <summary>Bản chương trình trên máy đang phát hành (khớp $Version trong scarlet-ai-runner.ps1).</summary>
    public const string RunnerVersion = "1.0";
    /// <summary>Máy coi là đang chạy khi hỏi việc trong khoảng này.</summary>
    public static readonly TimeSpan Online = TimeSpan.FromSeconds(45);
    /// <summary>Token đọc lại từ bộ nhớ đệm tính một phần mười khi cộng vào hạn mức.</summary>
    public const double CacheReadWeight = 0.1;
    private const int MaxToolResult = 20_000;
    private const int MaxPrompt = 600_000;

    public static string EngineName(string engine) => engine == Codex ? "ChatGPT (Codex)" : "Claude";
    public static string Label(string engine, string model) => $"{engine}-cli:{(model == "" ? "mặc định" : model)}";
    /// <summary>Mức suy nghĩ: Claude vừa; Codex thấp (đỡ tốn hạn mức gói).</summary>
    public static string Effort(string engine) => engine == Codex ? "low" : "medium";

    /// <summary>Tên mô hình đi vào dòng lệnh trên máy người dùng nên chỉ nhận chữ, số, chấm, gạch. Claude để trống = sonnet.</summary>
    public static string Model(string engine, string? model)
    {
        var m = (model ?? "").Trim().ToLowerInvariant();
        if (m != "" && !ModelName().IsMatch(m)) throw new ErpException("Tên mô hình chỉ gồm chữ thường, số, dấu chấm, dấu gạch (tối đa 40 ký tự).");
        return m == "" && engine == Claude ? ClaudeModels[0] : m;
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public static string NewToken() => "sserp_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>CLI máy tự báo: "claude 2.1.179;codex 0.178.0".</summary>
    public static List<(string Engine, string Version)> ParseEngines(string? text)
        => (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split(' ', 2)).Where(p => Engines.Contains(p[0].ToLowerInvariant()))
            .Select(p => (p[0].ToLowerInvariant(), p.Length > 1 ? p[1].Trim() : "")).DistinctBy(x => x.Item1).ToList();

    // ---------------- Gửi đi ----------------

    private static string Type(JsonElement b) => b.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";

    /// <summary>Phần cố định của lượt hỏi (giống hệt ở mọi vòng để CLI đọc lại bộ nhớ đệm): chỉ dẫn, danh sách công cụ, khuôn trả lời.</summary>
    public static string System(string system, IReadOnlyList<(string Name, string Description, Dictionary<string, object> Properties, List<string> Required)> tools)
    {
        if (tools.Count == 0) return system.Trim();
        var sb = new StringBuilder(system.Trim()).AppendLine().AppendLine();
        sb.AppendLine("[Công cụ tra cứu — máy chủ chạy giúp bạn, bạn không tự đọc tệp hay mạng. Dạng: tên(tham số); ? = không bắt buộc]");
        foreach (var t in tools) sb.Append("- ").Append(Signature(t.Name, t.Properties, t.Required)).Append(": ").AppendLine(t.Description);
        sb.AppendLine().AppendLine("[Cách trả lời — bắt buộc]");
        sb.AppendLine("Chỉ trả về duy nhất một đối tượng JSON, không thêm chữ nào trước hay sau, không bọc ```:");
        sb.AppendLine("- Cần tra cứu: {\"tool\": \"<tên công cụ>\", \"input\": { tham số }} (mỗi lần một công cụ)");
        sb.AppendLine("- Đã đủ thông tin: {\"answer\": \"<câu trả lời cho người dùng, dùng markdown được>\"}");
        return sb.ToString();
    }

    /// <summary>Chữ ký gọn thay cho JSON schema đầy đủ (đỡ tốn token).</summary>
    public static string Signature(string name, Dictionary<string, object> properties, List<string> required)
    {
        var parts = properties.Select(p =>
        {
            var v = p.Value is JsonElement je ? je : JsonSerializer.SerializeToElement(p.Value);
            var type = v.ValueKind == JsonValueKind.Object && v.TryGetProperty("enum", out var en) && en.ValueKind == JsonValueKind.Array
                ? string.Join('|', en.EnumerateArray().Select(x => x.ToString()))
                // Tham số lồng (mảng, đối tượng): đưa nguyên khuôn để mô hình điền đúng.
                : v.ValueKind == JsonValueKind.Object && (v.TryGetProperty("items", out _) || v.TryGetProperty("properties", out _)) ? v.GetRawText()
                : v.ValueKind == JsonValueKind.Object && v.TryGetProperty("type", out var ty) ? ty.ToString() : "any";
            var desc = v.ValueKind == JsonValueKind.Object && v.TryGetProperty("description", out var d) && !type.StartsWith('{') ? $" — {d.GetString()}" : "";
            return $"{p.Key}{(required.Contains(p.Key) ? "" : "?")}: {type}{desc}";
        });
        return $"{name}({string.Join("; ", parts)})";
    }

    /// <summary>Hội thoại dạng khối → chữ. Khối suy nghĩ bỏ qua; kết quả công cụ dài bị cắt.</summary>
    public static string Prompt(IReadOnlyList<(string Role, JsonElement Content)> messages, bool hasTools, bool mustAnswer)
    {
        var sb = new StringBuilder();
        var names = new Dictionary<string, string>();
        var single = messages.Count == 1;
        var results = false;
        foreach (var (role, content) in messages)
        {
            results = false;
            if (content.ValueKind != JsonValueKind.Array) continue;
            foreach (var b in content.EnumerateArray())
                switch (Type(b))
                {
                    case "text" when !string.IsNullOrWhiteSpace(b.GetProperty("text").GetString()):
                        sb.AppendLine((single ? "" : role == "user" ? "Người dùng: " : "Trợ lý: ") + b.GetProperty("text").GetString()!.Trim());
                        break;
                    case "tool_use":
                        names[b.GetProperty("id").GetString() ?? ""] = b.GetProperty("name").GetString() ?? "";
                        sb.AppendLine($"[Bạn đã gọi công cụ {b.GetProperty("name").GetString()} với {b.GetProperty("input").GetRawText()}]");
                        break;
                    case "tool_result":
                        results = true;
                        var text = !b.TryGetProperty("content", out var c) ? "" : c.ValueKind == JsonValueKind.String ? c.GetString() ?? ""
                            : string.Join('\n', c.EnumerateArray().Where(x => Type(x) == "text").Select(x => x.GetProperty("text").GetString()));
                        var err = b.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
                        sb.AppendLine($"[Kết quả công cụ {names.GetValueOrDefault(b.GetProperty("tool_use_id").GetString() ?? "", "?")}]: {(err ? "LỖI: " : "")}"
                            + (text.Length > MaxToolResult ? text[..MaxToolResult] + "… (cắt bớt)" : text));
                        break;
                }
        }
        if (hasTools && mustAnswer) sb.AppendLine("[Không gọi công cụ nữa — trả lời {\"answer\": …} bằng thông tin đang có]");
        else if (hasTools && results) sb.AppendLine("[Đủ thông tin thì trả lời ngay {\"answer\": …}; không gọi lại công cụ đã gọi với cùng tham số]");
        var s = sb.ToString();
        return s.Length <= MaxPrompt ? s : throw new ErpException("Hội thoại quá dài cho AI trên máy — mở hội thoại mới.");
    }

    /// <summary>Ảnh ở tin nhắn cuối (đọc phiếu).</summary>
    public static List<byte[]> Images(IReadOnlyList<(string Role, JsonElement Content)> messages)
        => messages.Count == 0 || messages[^1].Content.ValueKind != JsonValueKind.Array ? []
            : messages[^1].Content.EnumerateArray().Where(b => Type(b) == "image").Select(b => b.GetProperty("source").GetProperty("data").GetBytesFromBase64()).ToList();

    /// <summary>Công cụ + tham số đã gọi kể từ câu hỏi gần nhất: gọi trùng thì buộc trả lời, không chạy vòng vô ích.</summary>
    public static bool AlreadyCalled(IReadOnlyList<(string Role, JsonElement Content)> messages, string tool, JsonElement input)
    {
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i].Content.ValueKind != JsonValueKind.Array) continue;
            foreach (var b in messages[i].Content.EnumerateArray())
            {
                if (Type(b) == "tool_use" && b.GetProperty("name").GetString() == tool && JsonElement.DeepEquals(b.GetProperty("input"), input)) return true;
                if (messages[i].Role == "user" && Type(b) == "text") return false;
            }
        }
        return false;
    }

    // ---------------- Nhận về ----------------

    public sealed record Reply(string? Tool, JsonElement Input, string? Answer);

    /// <summary>JSON mô hình trả (chịu được chữ thừa, ```json). Không đúng khuôn → coi cả đoạn là câu trả lời.</summary>
    public static Reply ParseReply(string text)
    {
        var t = text.Trim();
        int s = t.IndexOf('{'), e = t.LastIndexOf('}');
        if (s >= 0 && e > s)
            try
            {
                using var doc = JsonDocument.Parse(t[s..(e + 1)], new JsonDocumentOptions { AllowTrailingCommas = true });
                var r = doc.RootElement;
                if (r.TryGetProperty("tool", out var tool) && tool.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tool.GetString()))
                    return new(tool.GetString()!.Trim(), r.TryGetProperty("input", out var i) && i.ValueKind == JsonValueKind.Object ? i.Clone() : JsonSerializer.SerializeToElement(new { }), null);
                if (r.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String) return new(null, default, a.GetString());
            }
            catch (JsonException) { }
        return new(null, default, t);
    }

    /// <summary>Error: câu báo cho người dùng (chưa đăng nhập, hết hạn mức…); null = thành công.</summary>
    public sealed record Output(string Text, long Input, long CacheWrite, long CacheRead, long Out, string? Error)
    {
        public long InputWeighted => Input + CacheWrite + (long)Math.Round(CacheRead * CacheReadWeight);
    }

    private static Output Fail(string message) => new("", 0, 0, 0, 0, message);
    private static string Short(string? s) => (s ?? "").Trim() is { Length: > 0 } t ? t.Length > 300 ? t[..300] + "…" : t : "(không có nội dung — kiểm tra lệnh trên máy đã đăng nhập chưa)";

    public static Output Parse(string engine, string? stdout, string? stderr, int exitCode) => engine == Codex ? ParseCodex(stdout, stderr, exitCode) : ParseClaude(stdout, stderr, exitCode);

    /// <summary><c>claude -p --output-format json | stream-json</c>: dòng kết quả cuối cùng.</summary>
    private static Output ParseClaude(string? stdout, string? stderr, int exitCode)
    {
        foreach (var line in (stdout ?? "").Split('\n').Reverse().Select(x => x.Trim()).Where(x => x.StartsWith('{')))
            try
            {
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                if (Type(r) != "result") continue;
                var text = r.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.String ? res.GetString() ?? "" : "";
                if (exitCode != 0 || (r.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True))
                    return Fail("Claude trên máy của bạn báo lỗi: " + Short(text != "" ? text : stderr) + (LoginHint().IsMatch(text + stderr) ? " — mở cửa sổ lệnh, gõ claude rồi đăng nhập lại (/login)." : ""));
                long Tok(string n) => r.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty(n, out var v) && v.TryGetInt64(out var x) ? x : 0;
                return new(text, Tok("input_tokens"), Tok("cache_creation_input_tokens"), Tok("cache_read_input_tokens"), Tok("output_tokens"), null);
            }
            catch (JsonException) { }
        return Fail("Claude trên máy của bạn không trả kết quả đọc được: " + Short(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr));
    }

    /// <summary><c>codex exec --json</c>: mỗi dòng một sự kiện; input_tokens gồm cả phần đọc bộ nhớ đệm.</summary>
    private static Output ParseCodex(string? stdout, string? stderr, int exitCode)
    {
        string? text = null, error = null;
        long input = 0, cached = 0, output = 0;
        foreach (var line in (stdout ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith('{')))
            try
            {
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                switch (Type(r))
                {
                    case "item.completed" when r.TryGetProperty("item", out var it) && Type(it) == "agent_message" && it.TryGetProperty("text", out var tx):
                        text = tx.GetString();
                        break;
                    case "turn.completed" when r.TryGetProperty("usage", out var u):
                        long Tok(string n) => u.TryGetProperty(n, out var v) && v.TryGetInt64(out var x) ? x : 0;
                        input += Tok("input_tokens"); cached += Tok("cached_input_tokens"); output += Tok("output_tokens");
                        break;
                    case "error" when r.TryGetProperty("message", out var m):
                        error = Inner(m.GetString());
                        break;
                    case "turn.failed" when r.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var em):
                        error ??= Inner(em.GetString());
                        break;
                }
            }
            catch (JsonException) { }
        if (error is null && exitCode == 0 && text is not null) return new(text, Math.Max(0, input - cached), 0, cached, output, null);
        var msg = error ?? (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr) ?? "";
        var hint = msg.Contains("not supported when using Codex", StringComparison.OrdinalIgnoreCase) || msg.Contains("model_not_found", StringComparison.OrdinalIgnoreCase)
            ? " — mô hình không dùng được với gói này hoặc bản Codex đã cũ: để trống mô hình, cập nhật Codex rồi chạy lại chương trình trên máy."
            : LoginHint().IsMatch(msg) ? " — đăng nhập lại trên máy (lệnh codex login)." : "";
        return Fail("ChatGPT (Codex) trên máy của bạn báo lỗi: " + Short(msg) + hint);
    }

    /// <summary>Thông điệp Codex có khi là cả JSON lỗi lồng bên trong.</summary>
    private static string? Inner(string? m)
    {
        if (m?.TrimStart().StartsWith('{') != true) return m;
        try
        {
            using var doc = JsonDocument.Parse(m);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var x))
                return x.GetString() + (e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? $" ({c.GetString()})" : "");
        }
        catch (JsonException) { }
        return m;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]{0,39}$")]
    private static partial Regex ModelName();
    [GeneratedRegex(@"log ?in|\b401\b|unauthori[sz]ed|authenticat", RegexOptions.IgnoreCase)]
    private static partial Regex LoginHint();
}
