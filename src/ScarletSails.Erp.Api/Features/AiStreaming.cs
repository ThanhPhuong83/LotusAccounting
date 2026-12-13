using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Nhận chữ mô hình đang viết (B5, 187) + token của lượt gọi dở (để ghi nhật ký khi người dùng bấm Dừng).</summary>
public sealed class AiStreamObserver(Func<string, Task> onText)
{
    public Task Text(string delta) => onText(delta);
    /// <summary>Token đọc của lượt gọi đang chạy (biết ngay khi bắt đầu trả lời) — lượt dở bị dừng vẫn ghi được.</summary>
    public long PartialInputTokens { get; set; }
}

/// <summary>
/// Gom luồng sự kiện Claude Messages API (SSE) thành các khối hoàn chỉnh — chung cho mọi loại khối: text (text_delta), thinking (thinking_delta +
/// signature_delta — giữ nguyên chữ ký để gửi lại), tool_use (input_json_delta ghép rồi đọc JSON), khối khác (redacted_thinking, fallback…) giữ nguyên như lúc bắt đầu.
/// Sau khối fallback (mô hình dự phòng tiếp lời giữa chừng): bỏ thinking / tool_use / khối lạ nằm trước khối fallback cuối, giữ text — đúng quy tắc gửi lại của API.
/// </summary>
public sealed class AnthropicStreamAccumulator
{
    private readonly SortedDictionary<int, JsonObject> _blocks = [];
    private readonly Dictionary<int, StringBuilder> _json = [];
    public string? Stop { get; private set; }
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }

    /// <summary>Xử lý một sự kiện; trả đoạn chữ mới (text_delta) để hiện dần, hoặc null.</summary>
    public string? Apply(JsonElement ev)
    {
        var type = ev.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "message_start":
                if (ev.TryGetProperty("message", out var m) && m.TryGetProperty("usage", out var u0)) ReadUsage(u0);
                return null;
            case "content_block_start":
            {
                var i = ev.GetProperty("index").GetInt32();
                var node = JsonNode.Parse(ev.GetProperty("content_block").GetRawText())!.AsObject();
                if (node["type"]?.GetValue<string>() == "tool_use") { node["input"] = new JsonObject(); _json[i] = new StringBuilder(); }
                _blocks[i] = node;
                return node["type"]?.GetValue<string>() == "text" ? node["text"]?.GetValue<string>() is { Length: > 0 } s ? s : null : null;
            }
            case "content_block_delta":
            {
                var i = ev.GetProperty("index").GetInt32();
                if (!_blocks.TryGetValue(i, out var b)) return null;
                var d = ev.GetProperty("delta");
                switch (d.GetProperty("type").GetString())
                {
                    case "text_delta":
                        var txt = d.GetProperty("text").GetString() ?? "";
                        b["text"] = (b["text"]?.GetValue<string>() ?? "") + txt;
                        return txt;
                    case "thinking_delta":
                        b["thinking"] = (b["thinking"]?.GetValue<string>() ?? "") + d.GetProperty("thinking").GetString();
                        return null;
                    case "signature_delta":
                        b["signature"] = (b["signature"]?.GetValue<string>() ?? "") + d.GetProperty("signature").GetString();
                        return null;
                    case "input_json_delta":
                        if (_json.TryGetValue(i, out var sb)) sb.Append(d.GetProperty("partial_json").GetString());
                        return null;
                    case "citations_delta":
                        var arr = b["citations"] as JsonArray ?? (JsonArray)(b["citations"] = new JsonArray());
                        arr.Add(JsonNode.Parse(d.GetProperty("citation").GetRawText()));
                        return null;
                    default:
                        return null;   // loại delta chưa biết: bỏ qua (khối vẫn giữ phần đã có)
                }
            }
            case "content_block_stop":
            {
                var i = ev.GetProperty("index").GetInt32();
                if (_json.Remove(i, out var sb) && _blocks.TryGetValue(i, out var b))
                {
                    var raw = sb.ToString();
                    JsonNode? input;
                    try { input = string.IsNullOrWhiteSpace(raw) ? new JsonObject() : JsonNode.Parse(raw); }
                    catch (JsonException) { input = null; }
                    // JSON tham số hỏng / cụt: để rỗng — vòng gọi công cụ báo lỗi tham số cho mô hình tự sửa.
                    b["input"] = input as JsonObject ?? new JsonObject();
                }
                return null;
            }
            case "message_delta":
                if (ev.TryGetProperty("delta", out var md) && md.TryGetProperty("stop_reason", out var sr) && sr.ValueKind == JsonValueKind.String) Stop = sr.GetString();
                if (ev.TryGetProperty("usage", out var u1)) ReadUsage(u1);
                return null;
            case "error":
                var msg = ev.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var em) ? em.GetString() : null;
                throw new AiCallException("Claude API báo lỗi giữa chừng" + (string.IsNullOrWhiteSpace(msg) ? "" : $" ({msg})") + " — thử lại sau.", 503);
            default:
                return null;   // ping, message_stop…
        }
    }

    /// <summary>usage: có iterations (nhiều lượt khi chuyển mô hình dự phòng) thì cộng các lượt, không thì lấy số tổng; chỉ ghi đè khi có số.</summary>
    private void ReadUsage(JsonElement u)
    {
        if (u.TryGetProperty("iterations", out var its) && its.ValueKind == JsonValueKind.Array && its.GetArrayLength() > 0)
        {
            long i = 0, o = 0;
            foreach (var it in its.EnumerateArray())
            {
                if (it.TryGetProperty("input_tokens", out var a) && a.ValueKind == JsonValueKind.Number) i += a.GetInt64();
                if (it.TryGetProperty("output_tokens", out var b) && b.ValueKind == JsonValueKind.Number) o += b.GetInt64();
            }
            InputTokens = i;
            OutputTokens = o;
            return;
        }
        if (u.TryGetProperty("input_tokens", out var x) && x.ValueKind == JsonValueKind.Number && x.GetInt64() > 0) InputTokens = x.GetInt64();
        if (u.TryGetProperty("output_tokens", out var y) && y.ValueKind == JsonValueKind.Number) OutputTokens = y.GetInt64();
    }

    public AiTurn Result()
    {
        var list = _blocks.Values.ToList();
        var lastFallback = list.FindLastIndex(b => b["type"]?.GetValue<string>() == "fallback");
        if (lastFallback > 0)
            list = list.Where((b, i) => i >= lastFallback || b["type"]?.GetValue<string>() == "text").ToList();
        return new AiTurn(list.Select(b => JsonSerializer.SerializeToElement(b)).ToList(), Stop, InputTokens, OutputTokens);
    }
}

/// <summary>Gom luồng chat completions (stream=true) thành một thân trả lời không luồng rồi dùng chung <see cref="AiGateway.FromOpenAi"/>.</summary>
public sealed class OpenAiStreamAccumulator
{
    private readonly StringBuilder _content = new();
    private readonly SortedDictionary<int, (string? Id, string? Name, StringBuilder Args)> _calls = [];
    private string? _finish;
    private JsonElement? _usage;

    /// <summary>Xử lý một dòng "data: …" (đã bỏ tiền tố); trả đoạn chữ mới hoặc null. "[DONE]" → null.</summary>
    public string? Apply(string data)
    {
        if (data == "[DONE]") return null;
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err))
            throw new AiCallException("Dịch vụ AI báo lỗi giữa chừng: " + (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var em) ? em.GetString() : err.ToString()), 502);
        if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object) _usage = u.Clone();
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return null;
        var ch = choices[0];
        if (ch.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String) _finish = f.GetString();
        if (!ch.TryGetProperty("delta", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        if (d.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
            foreach (var tc in tcs.EnumerateArray())
            {
                var idx = tc.TryGetProperty("index", out var ix) && ix.ValueKind == JsonValueKind.Number ? ix.GetInt32() : _calls.Count;
                var cur = _calls.TryGetValue(idx, out var c) ? c : (null, null, new StringBuilder());
                if (tc.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String) cur.Id = id.GetString();
                if (tc.TryGetProperty("function", out var fn))
                {
                    if (fn.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) cur.Name = (cur.Name ?? "") + n.GetString();
                    if (fn.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String) cur.Args.Append(a.GetString());
                }
                _calls[idx] = cur;
            }
        if (d.TryGetProperty("content", out var ct) && ct.ValueKind == JsonValueKind.String && ct.GetString() is { Length: > 0 } s)
        {
            _content.Append(s);
            return s;
        }
        return null;
    }

    public long? PromptTokens => _usage is { } u && u.TryGetProperty("prompt_tokens", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : null;

    public AiTurn Result()
    {
        var msg = new JsonObject { ["role"] = "assistant", ["content"] = _content.Length > 0 ? _content.ToString() : null };
        if (_calls.Count > 0)
            msg["tool_calls"] = new JsonArray(_calls.Values.Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args.ToString() },
            }).ToArray());
        var body = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = msg, ["finish_reason"] = _finish }) };
        if (_usage is { } u) body["usage"] = JsonNode.Parse(u.GetRawText());
        return AiGateway.FromOpenAi(JsonSerializer.SerializeToElement(body));
    }
}

/// <summary>
/// Đổi [ĐT:mã] về tên thật trên chữ đang chảy: mã có thể bị cắt giữa hai đoạn, nên giữ lại phần từ dấu "[" chưa đóng gần cuối (tối đa 48 ký tự)
/// tới đoạn sau; <see cref="Flush"/> khi hết lượt.
/// </summary>
public sealed class StreamUnmasker(AiMasker masker)
{
    private const int MaxHold = 48;
    private string _buf = "";

    public string Push(string chunk)
    {
        _buf += chunk;
        var open = _buf.LastIndexOf('[');
        var hold = open >= 0 && _buf.IndexOf(']', open) < 0 && _buf.Length - open <= MaxHold ? open : _buf.Length;
        var ready = _buf[..hold];
        _buf = _buf[hold..];
        return ready.Length == 0 ? "" : masker.Unmask(ready);
    }

    public string Flush()
    {
        var rest = _buf;
        _buf = "";
        return rest.Length == 0 ? "" : masker.Unmask(rest);
    }
}
