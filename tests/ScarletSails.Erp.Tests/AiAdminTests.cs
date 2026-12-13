using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Tests;

/// <summary>Quản trị AI (183): kiểm cấu hình nhà cung cấp, hạn mức, quy đổi hội thoại sang / từ chuẩn OpenAI.</summary>
public class AiAdminTests
{
    [Fact]
    public void Local_endpoint_detection()
    {
        Assert.True(AiRules.IsLocalEndpoint("http://localhost:11434/v1/chat/completions"));
        Assert.True(AiRules.IsLocalEndpoint("http://127.0.0.1:1234/v1/chat/completions"));
        Assert.True(AiRules.IsLocalEndpoint("http://[::1]:8080/v1"));
        Assert.True(AiRules.IsLocalEndpoint("http://host.docker.internal:11434/v1"));
        Assert.False(AiRules.IsLocalEndpoint("http://localhost.evil.com/v1"));
        Assert.False(AiRules.IsLocalEndpoint("http://192.168.1.10:11434/v1"));
        Assert.False(AiRules.IsLocalEndpoint(null));
    }

    [Fact]
    public void Provider_validation()
    {
        Assert.Empty(AiRules.ValidateProvider("anthropic", "claude-opus-5-5", null, "medium", 16000, false));      // khoá của máy chủ
        Assert.Empty(AiRules.ValidateProvider("openai", "qwen", "http://localhost:11434/v1/chat/completions", null, 4096, false));
        Assert.Empty(AiRules.ValidateProvider("openai", "gpt-x", "https://api.openai.com/v1/chat/completions", null, 4096, true));
        Assert.Contains(AiRules.ValidateProvider("openai", "gpt-x", "https://api.openai.com/v1/chat/completions", null, 4096, false), e => e.Contains("cần khoá"));
        Assert.Contains(AiRules.ValidateProvider("openai", "m", "http://10.0.0.5/v1/chat/completions", null, 4096, true), e => e.Contains("https"));
        Assert.Contains(AiRules.ValidateProvider("openai", "m", null, null, 4096, true), e => e.Contains("địa chỉ đầy đủ"));
        Assert.Contains(AiRules.ValidateProvider("openai", "m", "https://x/<resource>/v1", null, 4096, true), e => e.Contains("không hợp lệ"));
        Assert.Contains(AiRules.ValidateProvider("openai", "m", "https://u:p@x.com/v1", null, 4096, true), e => e.Contains("mật khẩu"));
        Assert.Contains(AiRules.ValidateProvider("openai", "m", "https://x.com/v1", "high", 4096, true), e => e.Contains("chỉ dùng cho Claude"));
        Assert.Equal(5, AiRules.ValidateProvider("x", " ", null, "max", 100, false).Count);
    }

    [Fact]
    public void Quota_and_block()
    {
        Assert.Equal(100, AiRules.EffectiveLimit(null, 100));
        Assert.Equal(0, AiRules.EffectiveLimit(0, 100));                 // riêng: không giới hạn
        Assert.Equal(50, AiRules.EffectiveLimit(50, 0));
        Assert.Null(AiRules.Block(true, true, 0, 999_999));               // 0 = không giới hạn
        Assert.Null(AiRules.Block(true, true, 1000, 999));
        Assert.Contains("hết hạn mức", AiRules.Block(true, true, 1000, 1000));
        Assert.Contains("tắt", AiRules.Block(false, true, 0, 0));
        Assert.Contains("tạm ngừng", AiRules.Block(true, false, 0, 0));
        Assert.Single(AiRules.ValidateQuota(-1));
        Assert.Empty(AiRules.ValidateQuota(null));
        Assert.Equal("••••wxyz", AiRules.MaskKey("sk-abcdefghwxyz"));
        Assert.Equal("••••", AiRules.MaskKey("short"));
        Assert.Null(AiRules.MaskKey(null));
    }

    private static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();

    [Fact]
    public void Conversation_to_openai_messages()
    {
        var msgs = new List<AiMessage>
        {
            new("user", J("""[{"type":"text","text":"Doanh thu tháng 1?"}]""")),
            new("assistant", J("""[{"type":"thinking","thinking":"...","signature":"x"},{"type":"text","text":"Để tra."},{"type":"tool_use","id":"tu1","name":"sales","input":{"from":"2026-01-01"}}]""")),
            new("user", J("""[{"type":"tool_result","tool_use_id":"tu1","content":"{\"revenue\":5}","is_error":false}]""")),
            new("assistant", J("""[{"type":"text","text":"5 đ"}]""")),
        };
        var arr = AiGateway.ToOpenAiMessages("SYS", msgs);
        Assert.Equal(5, arr.Count);
        Assert.Equal("system", (string?)arr[0]!["role"]);
        Assert.Equal("Doanh thu tháng 1?", (string?)arr[1]!["content"]);
        Assert.Equal("Để tra.", (string?)arr[2]!["content"]);                     // bỏ khối suy nghĩ
        Assert.Equal("tu1", (string?)arr[2]!["tool_calls"]![0]!["id"]);
        Assert.Equal("""{"from":"2026-01-01"}""", (string?)arr[2]!["tool_calls"]![0]!["function"]!["arguments"]);
        Assert.Equal("tool", (string?)arr[3]!["role"]);
        Assert.Equal("tu1", (string?)arr[3]!["tool_call_id"]);
        Assert.Equal("{\"revenue\":5}", (string?)arr[3]!["content"]);
        Assert.Equal("5 đ", (string?)arr[4]!["content"]);
        var err = AiGateway.ToOpenAiMessages("S", [new("user", J("""[{"type":"tool_result","tool_use_id":"a","content":"Dừng.","is_error":true}]"""))]);
        Assert.Equal("LỖI: Dừng.", (string?)err[1]!["content"]);
    }

    [Fact]
    public void Openai_response_to_blocks()
    {
        var t = AiGateway.FromOpenAi(J("""
            {"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"c1","type":"function","function":{"name":"sales","arguments":"{\"from\":\"2026-01-01\"}"}}]},"finish_reason":"tool_calls"}],
             "usage":{"prompt_tokens":120,"completion_tokens":30}}
            """));
        Assert.Equal("tool_use", t.Stop);
        Assert.Equal(120, t.InputTokens);
        Assert.Equal(30, t.OutputTokens);
        var b = Assert.Single(t.Blocks);
        Assert.Equal("tool_use", b.GetProperty("type").GetString());
        Assert.Equal("c1", b.GetProperty("id").GetString());
        Assert.Equal("2026-01-01", b.GetProperty("input").GetProperty("from").GetString());

        var t2 = AiGateway.FromOpenAi(J("""{"choices":[{"message":{"content":"Xin chào"},"finish_reason":"stop"}]}"""));
        Assert.Equal("end_turn", t2.Stop);
        Assert.Equal("Xin chào", Assert.Single(t2.Blocks).GetProperty("text").GetString());
        Assert.Equal(0, t2.InputTokens);
        Assert.Equal("max_tokens", AiGateway.FromOpenAi(J("""{"choices":[{"message":{"content":"a"},"finish_reason":"length"}]}""")).Stop);
        Assert.Equal("refusal", AiGateway.FromOpenAi(J("""{"choices":[{"message":{"content":""},"finish_reason":"content_filter"}]}""")).Stop);
        // tham số hỏng → đối tượng rỗng (công cụ báo thiếu tham số cho mô hình)
        var t3 = AiGateway.FromOpenAi(J("""{"choices":[{"message":{"tool_calls":[{"function":{"name":"x","arguments":"{hỏng"}}]},"finish_reason":"tool_calls"}]}"""));
        Assert.Equal(JsonValueKind.Object, t3.Blocks[0].GetProperty("input").ValueKind);
        Assert.StartsWith("call_", t3.Blocks[0].GetProperty("id").GetString());
    }
}
