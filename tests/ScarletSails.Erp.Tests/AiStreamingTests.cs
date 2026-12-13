using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Trả lời dạng luồng (187): gom sự kiện Claude / chuẩn OpenAI thành lượt hoàn chỉnh, đổi [ĐT:mã] trên chữ đang chảy, câu trả lời khi dừng.</summary>
public class AiStreamingTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static AnthropicStreamAccumulator Feed(params string[] events)
    {
        var acc = new AnthropicStreamAccumulator();
        foreach (var e in events) acc.Apply(J(e));
        return acc;
    }

    private const string Start = """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","content":[],"usage":{"input_tokens":120,"output_tokens":1}}}""";

    [Fact]
    public void Anthropic_text_thinking_and_tool_use_are_rebuilt()
    {
        var acc = new AnthropicStreamAccumulator();
        var shown = new List<string?>();
        foreach (var e in new[]
        {
            Start,
            """{"type":"ping"}""",
            """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"Cần tra "}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"số dư."}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"sig-abc"}}""",
            """{"type":"content_block_stop","index":0}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}""",
            """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Để "}}""",
            """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"tra."}}""",
            """{"type":"content_block_stop","index":1}""",
            """{"type":"content_block_start","index":2,"content_block":{"type":"tool_use","id":"toolu_1","name":"find_accounts","input":{}}}""",
            """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":"{\"query\": \"Công"}}""",
            """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":" nợ\"}"}}""",
            """{"type":"content_block_stop","index":2}""",
            """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":42}}""",
            """{"type":"message_stop"}""",
        }) shown.Add(acc.Apply(J(e)));

        Assert.Equal(["Để ", "tra."], shown.Where(s => s is not null));
        Assert.Equal(120, acc.InputTokens);
        var t = acc.Result();
        Assert.Equal("tool_use", t.Stop);
        Assert.Equal((120, 42), (t.InputTokens, t.OutputTokens));
        Assert.Equal(3, t.Blocks.Count);
        Assert.Equal("Cần tra số dư.", t.Blocks[0].GetProperty("thinking").GetString());
        Assert.Equal("sig-abc", t.Blocks[0].GetProperty("signature").GetString());
        Assert.Equal("Để tra.", t.Blocks[1].GetProperty("text").GetString());
        Assert.Equal("Công nợ", t.Blocks[2].GetProperty("input").GetProperty("query").GetString());
        Assert.Equal("toolu_1", t.Blocks[2].GetProperty("id").GetString());
    }

    [Fact]
    public void Anthropic_broken_tool_json_becomes_empty_input_and_unknown_blocks_kept()
    {
        var t = Feed(Start,
            """{"type":"content_block_start","index":0,"content_block":{"type":"redacted_thinking","data":"xyz"}}""",
            """{"type":"content_block_stop","index":0}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"t","name":"x","input":{}}}""",
            """{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"a\": "}}""",
            """{"type":"content_block_stop","index":1}""",
            """{"type":"message_delta","delta":{"stop_reason":"max_tokens"},"usage":{"output_tokens":5}}""").Result();
        Assert.Equal("xyz", t.Blocks[0].GetProperty("data").GetString());
        Assert.Equal(JsonValueKind.Object, t.Blocks[1].GetProperty("input").ValueKind);
        Assert.Empty(t.Blocks[1].GetProperty("input").EnumerateObject());
        Assert.Equal("max_tokens", t.Stop);
    }

    [Fact]
    public void Anthropic_after_fallback_only_text_before_it_is_kept_and_iterations_summed()
    {
        var t = Feed(Start,
            """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"a","signature":"s1"}}""",
            """{"type":"content_block_stop","index":0}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":"Phần đầu. "}}""",
            """{"type":"content_block_stop","index":1}""",
            """{"type":"content_block_start","index":2,"content_block":{"type":"fallback","model":"m2"}}""",
            """{"type":"content_block_stop","index":2}""",
            """{"type":"content_block_start","index":3,"content_block":{"type":"text","text":""}}""",
            """{"type":"content_block_delta","index":3,"delta":{"type":"text_delta","text":"Phần sau."}}""",
            """{"type":"content_block_stop","index":3}""",
            """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":9,"iterations":[{"input_tokens":120,"output_tokens":4},{"input_tokens":130,"output_tokens":5}]}}""").Result();
        Assert.Equal(["text", "fallback", "text"], t.Blocks.Select(b => b.GetProperty("type").GetString()));
        Assert.Equal((250, 9), (t.InputTokens, t.OutputTokens));
    }

    [Fact]
    public void Anthropic_error_event_throws()
    {
        var e = Assert.Throws<AiCallException>(() => Feed(Start, """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"""));
        Assert.Contains("Overloaded", e.Message);
        Assert.Equal(503, e.Status);
    }

    [Fact]
    public void OpenAi_chunks_rebuild_content_tool_calls_and_usage()
    {
        var acc = new OpenAiStreamAccumulator();
        var shown = new List<string?>();
        foreach (var d in new[]
        {
            """{"choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"content":"Để "},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"content":"tra."},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"find_accounts","arguments":""}}]},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":1,"id":"call_2","type":"function","function":{"name":"partner_balances","arguments":"{\"account\":"}}]},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"query\":\"131\"}"}}]},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":1,"function":{"arguments":"\"331\"}"}}]},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""",
            """{"choices":[],"usage":{"prompt_tokens":80,"completion_tokens":15,"total_tokens":95}}""",
            "[DONE]",
        }) shown.Add(acc.Apply(d));

        Assert.Equal(["Để ", "tra."], shown.Where(s => s is not null));
        Assert.Equal(80, acc.PromptTokens);
        var t = acc.Result();
        Assert.Equal("tool_use", t.Stop);
        Assert.Equal((80, 15), (t.InputTokens, t.OutputTokens));
        var uses = t.Blocks.Where(b => b.GetProperty("type").GetString() == "tool_use").ToList();
        Assert.Equal(2, uses.Count);
        Assert.Equal("131", uses[0].GetProperty("input").GetProperty("query").GetString());
        Assert.Equal("331", uses[1].GetProperty("input").GetProperty("account").GetString());
        Assert.Equal("Để tra.", t.Blocks.First(b => b.GetProperty("type").GetString() == "text").GetProperty("text").GetString());
    }

    [Fact]
    public void OpenAi_error_chunk_throws_and_missing_usage_is_unknown()
    {
        var acc = new OpenAiStreamAccumulator();
        acc.Apply("""{"choices":[{"index":0,"delta":{"content":"OK"},"finish_reason":"stop"}]}""");
        Assert.Null(acc.PromptTokens);
        Assert.Throws<AiCallException>(() => acc.Apply("""{"error":{"message":"quota"}}"""));
    }

    private static AiMasker Masker() => new(new AiPrivacySettings(), [new PartnerRef("KH001", "Công ty TNHH Thương mại An Phát")]);

    [Fact]
    public void Unmasker_holds_a_code_split_across_chunks()
    {
        var u = new StreamUnmasker(Masker());
        Assert.Equal("Khách ", u.Push("Khách [ĐT:K"));
        Assert.Equal("", u.Push("H0"));
        Assert.Equal("Công ty TNHH Thương mại An Phát nợ nhiều.", u.Push("01] nợ nhiều."));
        Assert.Equal("", u.Flush());
    }

    [Fact]
    public void Unmasker_releases_a_lone_bracket_and_flushes_the_rest()
    {
        var u = new StreamUnmasker(Masker());
        Assert.Equal("Mảng ", u.Push("Mảng [1, 2"));
        Assert.Equal("[1, 2" + new string('x', 50), u.Push(new string('x', 50)));   // quá 48 ký tự mà chưa đóng: không phải mã
        Assert.Equal("", u.Push("[ĐT:KH"));
        Assert.Equal("[ĐT:KH", u.Flush());   // hết lượt: trả nguyên phần còn giữ
    }

    [Fact]
    public void Stopped_answer_keeps_masked_copy_for_the_model()
    {
        var shown = AssistantService.StoppedAnswer(" Khách [ĐT:KH001] nợ ", Masker(), out var raw);
        Assert.Equal("Khách [ĐT:KH001] nợ\n\n(Đã dừng.)", raw);
        Assert.Equal("Khách Công ty TNHH Thương mại An Phát nợ\n\n(Đã dừng.)", shown);
        Assert.Equal("(Đã dừng.)", AssistantService.StoppedAnswer("  ", Masker(), out raw));
        Assert.Equal("(Đã dừng.)", raw);
    }
}
